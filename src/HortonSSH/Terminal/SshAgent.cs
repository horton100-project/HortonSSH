using System.Buffers.Binary;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Renci.SshNet;
using Renci.SshNet.Security;

namespace HortonSSH.Terminal;

/// <summary>A public key held by an SSH agent. Source: "openssh" or "pageant".</summary>
public sealed record AgentKey(string Source, byte[] Blob, string Comment, string Type);

/// <summary>
/// Minimal SSH agent client (RFC 9987): lists the keys and asks the agent to sign. The private key
/// never leaves the agent. Agents: the OpenSSH agent (Windows named pipe, or SSH_AUTH_SOCK on
/// Linux / macOS – the macOS one can take its keys from the Keychain) and PuTTY Pageant on Windows.
/// All calls are blocking – use them from a background thread.
/// </summary>
public static class SshAgent
{
    const byte Failure = 5, RequestIdentities = 11, IdentitiesAnswer = 12, SignRequest = 13, SignResponse = 14;
    const uint RsaSha2_512 = 4;
    const int MaxMessage = 256 * 1024;

    /// <summary>
    /// At most this many agent keys are offered. Servers drop the connection after a few failed
    /// attempts (OpenSSH: MaxAuthTries 6), and the password must still get its turn.
    /// </summary>
    public const int MaxKeys = 5;

    /// <summary>Keys of every reachable agent (duplicates removed). Empty when there is no agent.</summary>
    public static List<AgentKey> GetKeys()
    {
        var keys = new List<AgentKey>();
        var seen = new HashSet<string>();
        foreach (var source in Sources())
        {
            try
            {
                foreach (var k in ParseIdentities(source, Request(source, new[] { RequestIdentities }, TimeSpan.FromSeconds(3))))
                    if (seen.Add(Convert.ToBase64String(k.Blob))) keys.Add(k);
            }
            catch { /* this agent is not running or did not answer */ }
        }
        return keys;
    }

    static IEnumerable<string> Sources()
    {
        if (OperatingSystem.IsWindows())
        {
            yield return "openssh";
            yield return "pageant";
        }
        else if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SSH_AUTH_SOCK")))
            yield return "openssh";
    }

    /// <summary>Signs data with the agent's key. Returns the SSH signature blob (algorithm name + signature).</summary>
    public static byte[] Sign(AgentKey key, byte[] data, uint flags)
    {
        var w = new Writer();
        w.Byte(SignRequest);
        w.String(key.Blob);
        w.String(data);
        w.UInt32(flags);
        // Long timeout: the agent may ask the user first (confirm prompt, hardware key touch).
        var resp = Request(key.Source, w.ToArray(), TimeSpan.FromSeconds(60));
        if (resp.Length == 0 || resp[0] != SignResponse)
            throw new InvalidOperationException("The SSH agent refused to sign.");
        var r = new Reader(resp, 1);
        return r.String();
    }

    static List<AgentKey> ParseIdentities(string source, byte[] resp)
    {
        var list = new List<AgentKey>();
        if (resp.Length == 0 || resp[0] != IdentitiesAnswer) return list;
        var r = new Reader(resp, 1);
        var n = r.UInt32();
        for (uint i = 0; i < n && i < 100; i++)
        {
            var blob = r.String();
            var comment = Encoding.UTF8.GetString(r.String());
            var type = Encoding.ASCII.GetString(new Reader(blob, 0).String());
            list.Add(new AgentKey(source, blob, comment, type));
        }
        return list;
    }

    /// <summary>One request / answer. msg = message type + payload (without the length).</summary>
    static byte[] Request(string source, byte[] msg, TimeSpan timeout)
    {
        if (source == "pageant")
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
            return Pageant.Request(msg);
        }
        using var stream = OpenOpenSsh(timeout);
        // The whole exchange under one time limit (a pipe read has no timeout of its own on Windows).
        using var cts = new CancellationTokenSource(timeout);
        return RoundTrip(stream, msg, cts.Token).GetAwaiter().GetResult();
    }

    static async Task<byte[]> RoundTrip(Stream stream, byte[] msg, CancellationToken ct)
    {
        var len = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(len, (uint)msg.Length);
        await stream.WriteAsync(len, ct);
        await stream.WriteAsync(msg, ct);
        await stream.FlushAsync(ct);
        await stream.ReadExactlyAsync(len, ct);
        var n = BinaryPrimitives.ReadUInt32BigEndian(len);
        if (n == 0 || n > MaxMessage) throw new InvalidDataException("Bad SSH agent answer.");
        var resp = new byte[n];
        await stream.ReadExactlyAsync(resp, ct);
        return resp;
    }

    static Stream OpenOpenSsh(TimeSpan timeout)
    {
        if (OperatingSystem.IsWindows())
        {
            var pipe = new NamedPipeClientStream(".", "openssh-ssh-agent", PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                pipe.Connect(200);
                CheckPipeOwner(pipe);
            }
            catch { pipe.Dispose(); throw; }
            return pipe;
        }
        var path = Environment.GetEnvironmentVariable("SSH_AUTH_SOCK") ?? throw new InvalidOperationException("SSH_AUTH_SOCK is not set.");
        var sock = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            sock.Connect(new UnixDomainSocketEndPoint(path));
            sock.ReceiveTimeout = sock.SendTimeout = (int)timeout.TotalMilliseconds;
        }
        catch { sock.Dispose(); throw; }
        return new NetworkStream(sock, ownsSocket: true);
    }

    /// <summary>The usual key files of the ssh command, tried in this order when nothing else is set.</summary>
    static readonly string[] DefaultKeyFiles = { "id_ed25519", "id_ecdsa", "id_rsa" };

    /// <summary>
    /// The keys tried automatically when a session has no key file, like the ssh command: the agent's
    /// keys, then ~/.ssh/id_ed25519, id_ecdsa, id_rsa if they open without a passphrase and are not in
    /// the agent already. At most MaxKeys in all.
    /// </summary>
    public static List<IPrivateKeySource> AutoKeys()
    {
        var agent = GetKeys();
        var list = agent.Take(MaxKeys).Select(KeySource).ToList();
        var inAgent = agent.Select(k => Convert.ToBase64String(k.Blob)).ToHashSet();
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
        foreach (var name in DefaultKeyFiles)
        {
            if (list.Count >= MaxKeys) break;
            var path = Path.Combine(dir, name);
            if (!File.Exists(path)) continue;
            if (PublicBlob(path + ".pub") is { } blob && inAgent.Contains(Convert.ToBase64String(blob))) continue;
            try { list.Add(new PrivateKeyFile(path)); }
            catch { /* needs a passphrase or not a key: skipped, like ssh without a terminal */ }
        }
        return list;
    }

    /// <summary>The key blob from an OpenSSH .pub file ("type base64 comment"), or null.</summary>
    static byte[]? PublicBlob(string pubPath)
    {
        try
        {
            if (!File.Exists(pubPath)) return null;
            var parts = File.ReadAllText(pubPath).Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 ? Convert.FromBase64String(parts[1]) : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// The agent pipe must belong to this user, SYSTEM (the OpenSSH agent service) or the administrators.
    /// Otherwise another local user could have taken the name while the service was not running and would
    /// see what is signed (the private key never, but enough to stall or watch the login).
    /// </summary>
    [SupportedOSPlatform("windows")]
    static void CheckPipeOwner(NamedPipeClientStream pipe)
    {
        var owner = pipe.GetAccessControl().GetOwner(typeof(System.Security.Principal.SecurityIdentifier))
                    as System.Security.Principal.SecurityIdentifier;
        var me = System.Security.Principal.WindowsIdentity.GetCurrent().User;
        bool ok = owner != null && ((me != null && owner.Equals(me))
            || owner.IsWellKnown(System.Security.Principal.WellKnownSidType.LocalSystemSid)
            || owner.IsWellKnown(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid));
        if (!ok) throw new UnauthorizedAccessException("The SSH agent pipe belongs to another user: not used.");
    }

    /// <summary>The SSH.NET key source for one agent key: the agent signs, SSH.NET sends.</summary>
    public static IPrivateKeySource KeySource(AgentKey key) => new AgentKeySource(key);

    sealed class AgentKeySource : IPrivateKeySource
    {
        public AgentKeySource(AgentKey key)
        {
            // RSA: offer the SHA-2 signature only (one try per key; plain ssh-rsa/SHA-1 is disabled on current servers).
            HostKeyAlgorithms = key.Type switch
            {
                "ssh-rsa" => new HostAlgorithm[] { new AgentAlgorithm("rsa-sha2-512", key, RsaSha2_512) },
                "ssh-rsa-cert-v01@openssh.com" => new HostAlgorithm[] { new AgentAlgorithm("rsa-sha2-512-cert-v01@openssh.com", key, RsaSha2_512) },
                _ => new HostAlgorithm[] { new AgentAlgorithm(key.Type, key, 0) }
            };
        }

        public IReadOnlyCollection<HostAlgorithm> HostKeyAlgorithms { get; }
    }

    sealed class AgentAlgorithm : HostAlgorithm
    {
        readonly AgentKey _key;
        readonly uint _flags;

        public AgentAlgorithm(string name, AgentKey key, uint flags) : base(name)
        {
            _key = key;
            _flags = flags;
        }

        public override byte[] Data => _key.Blob;

        public override byte[] Sign(byte[] data)
        {
            try { return SshAgent.Sign(_key, data, _flags); }
            catch
            {
                // The agent refused or went away: send an empty signature, the server rejects this key
                // and the login goes on with the next method (password).
                var w = new Writer();
                w.String(Encoding.ASCII.GetBytes(Name));
                w.String(Array.Empty<byte>());
                return w.ToArray();
            }
        }

        public override bool VerifySignature(byte[] data, byte[] signature) => false; // client side only
    }

    // ---------- PuTTY Pageant (Windows): the classic WM_COPYDATA + shared memory protocol ----------

    [SupportedOSPlatform("windows")]
    static class Pageant
    {
        const uint AgentCopyDataId = 0x804e50ba;
        const int WmCopyData = 0x004A;
        const uint PageReadWrite = 0x04, FileMapWrite = 0x0002;
        const int MapSize = 8192;

        [StructLayout(LayoutKind.Sequential)]
        struct CopyDataStruct
        {
            public IntPtr dwData;
            public int cbData;
            public IntPtr lpData;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr FindWindow(string className, string windowName);

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref CopyDataStruct lParam);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
        static extern IntPtr CreateFileMapping(IntPtr hFile, IntPtr attributes, uint protect, uint sizeHigh, uint sizeLow, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr MapViewOfFile(IntPtr mapping, uint access, uint offsetHigh, uint offsetLow, UIntPtr bytes);

        [DllImport("kernel32.dll")]
        static extern bool UnmapViewOfFile(IntPtr address);

        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll")]
        static extern uint GetCurrentThreadId();

        static readonly IntPtr InvalidHandle = new(-1);

        public static byte[] Request(byte[] msg)
        {
            if (msg.Length + 4 > MapSize) throw new InvalidDataException("Request too long for Pageant.");
            var hwnd = FindWindow("Pageant", "Pageant");
            if (hwnd == IntPtr.Zero) throw new InvalidOperationException("Pageant is not running.");

            var name = $"PageantRequest{GetCurrentThreadId():x8}";
            var mapping = CreateFileMapping(InvalidHandle, IntPtr.Zero, PageReadWrite, 0, MapSize, name);
            if (mapping == IntPtr.Zero) throw new InvalidOperationException("CreateFileMapping failed.");
            var view = IntPtr.Zero;
            var nameMem = IntPtr.Zero;
            try
            {
                view = MapViewOfFile(mapping, FileMapWrite, 0, 0, UIntPtr.Zero);
                if (view == IntPtr.Zero) throw new InvalidOperationException("MapViewOfFile failed.");

                var req = new byte[4 + msg.Length];
                BinaryPrimitives.WriteUInt32BigEndian(req, (uint)msg.Length);
                msg.CopyTo(req, 4);
                Marshal.Copy(req, 0, view, req.Length);

                nameMem = Marshal.StringToHGlobalAnsi(name);
                var cds = new CopyDataStruct { dwData = new IntPtr(AgentCopyDataId), cbData = name.Length + 1, lpData = nameMem };
                if (SendMessage(hwnd, WmCopyData, IntPtr.Zero, ref cds) == IntPtr.Zero)
                    throw new InvalidOperationException("Pageant did not answer.");

                var lenBytes = new byte[4];
                Marshal.Copy(view, lenBytes, 0, 4);
                var n = BinaryPrimitives.ReadUInt32BigEndian(lenBytes);
                if (n == 0 || n + 4 > MapSize) throw new InvalidDataException("Bad Pageant answer.");
                var resp = new byte[n];
                Marshal.Copy(view + 4, resp, 0, (int)n);
                return resp;
            }
            finally
            {
                if (nameMem != IntPtr.Zero) Marshal.FreeHGlobal(nameMem);
                if (view != IntPtr.Zero) UnmapViewOfFile(view);
                CloseHandle(mapping);
            }
        }
    }

    // ---------- SSH wire format ----------

    sealed class Writer
    {
        readonly MemoryStream _ms = new();
        public void Byte(byte b) => _ms.WriteByte(b);
        public void UInt32(uint v)
        {
            Span<byte> b = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(b, v);
            _ms.Write(b);
        }
        public void String(byte[] s)
        {
            UInt32((uint)s.Length);
            _ms.Write(s);
        }
        public byte[] ToArray() => _ms.ToArray();
    }

    sealed class Reader
    {
        readonly byte[] _b;
        int _p;
        public Reader(byte[] b, int start) { _b = b; _p = start; }
        public uint UInt32()
        {
            if (_p + 4 > _b.Length) throw new InvalidDataException("Truncated SSH agent message.");
            var v = BinaryPrimitives.ReadUInt32BigEndian(_b.AsSpan(_p, 4));
            _p += 4;
            return v;
        }
        public byte[] String()
        {
            var n = UInt32();
            if (n > (uint)(_b.Length - _p)) throw new InvalidDataException("Truncated SSH agent message.");
            var s = _b.AsSpan(_p, (int)n).ToArray();
            _p += (int)n;
            return s;
        }
    }
}

/// <summary>
/// Password login that asks for the password only when the server gets to it – after the agent
/// keys were tried. Cancelling the question = this method fails (the next one is tried).
/// </summary>
public sealed class LazyPasswordAuthenticationMethod : AuthenticationMethod
{
    readonly Func<string?> _getPassword;

    public LazyPasswordAuthenticationMethod(string username, Func<string?> getPassword) : base(username)
    {
        _getPassword = getPassword;
    }

    public override string Name => "password";

    public override AuthenticationResult Authenticate(Session session)
    {
        var password = _getPassword();
        if (string.IsNullOrEmpty(password)) return AuthenticationResult.Failure;
        using var inner = new PasswordAuthenticationMethod(Username, password);
        var result = inner.Authenticate(session);
        AllowedAuthentications = inner.AllowedAuthentications;
        return result;
    }
}
