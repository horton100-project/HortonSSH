using Renci.SshNet;
using HortonSSH.Models;
using HortonSSH.Services;

namespace HortonSSH.Terminal;

/// <summary>A jump host with the credentials already collected.</summary>
public sealed record JumpHop(SessionEntry Session, string User, string? Password, PrivateKeyFile? Key);

/// <summary>
/// The way to one server: optional jump hosts (each reached through a local tunnel on the previous one),
/// then the target. Used for both the terminal (SshClient) and the file panel (SftpClient).
/// Connect() is blocking – call it from a background thread.
/// </summary>
public sealed class SshRoute : IDisposable
{
    /// <summary>Jump hosts to go through, outermost first. Empty = direct connection.</summary>
    public List<JumpHop> Jumps { get; } = new();

    /// <summary>Asked when a server presents its host key. Return true to trust. (host, port, keyType, sha256)</summary>
    public Func<string, int, string, string, bool>? VerifyHostKey { get; set; }

    /// <summary>Asked for keyboard-interactive prompts (e.g. OTP / 2FA codes). (hop name, prompt, echo) -> answer or null.</summary>
    public Func<string, string, bool, string?>? AskPrompt { get; set; }

    /// <summary>
    /// Asked (background thread) when a server wants a password that was not given up front – this
    /// happens when the SSH agent keys were tried first. (hop, user) -> password or null (cancel).
    /// </summary>
    public Func<SessionEntry, string, string?>? AskPassword { get; set; }

    /// <summary>Passwords typed in through AskPassword, by session id (kept for reconnect / SFTP).</summary>
    public Dictionary<Guid, string> AskedPasswords { get; } = new();

    /// <summary>Keepalive for every connection on the route. Timeout.InfiniteTimeSpan = off.</summary>
    public TimeSpan KeepAlive { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>A connection on the route failed (background thread).</summary>
    public event Action<string?>? Error;

    /// <summary>The hop being connected right now (for error messages): a jump host or the target.</summary>
    public SessionEntry? CurrentHop { get; private set; }

    readonly object _lock = new();
    readonly List<BaseClient> _clients = new();          // jump hosts first, target last
    readonly List<ForwardedPortLocal> _forwards = new();
    bool _disposed;

    public T Connect<T>(SessionEntry target, string user, string? password, PrivateKeyFile? key,
                        Func<ConnectionInfo, T> factory) where T : BaseClient
    {
        SshClient? prev = null;
        foreach (var j in Jumps)
        {
            CurrentHop = j.Session;
            var (h, p) = prev == null ? (j.Session.Host, j.Session.Port) : OpenTunnel(prev, j.Session.Host, j.Session.Port);
            var jc = Track(new SshClient(BuildInfo(h, p, j.Session, j.User, j.Password, j.Key, first: prev == null)), j.Session);
            jc.Connect();
            prev = jc;
        }

        CurrentHop = target;
        var (th, tp) = prev == null ? (target.Host, target.Port) : OpenTunnel(prev, target.Host, target.Port);
        var client = Track(factory(BuildInfo(th, tp, target, user, password, key, first: prev == null)), target);
        client.Connect();
        return client;
    }

    /// <summary>127.0.0.1:(free port) on this PC -> host:port as seen from the jump host.</summary>
    (string Host, int Port) OpenTunnel(SshClient via, string host, int port)
    {
        var fwd = new ForwardedPortLocal("127.0.0.1", 0, host, (uint)port);
        via.AddForwardedPort(fwd);
        lock (_lock) _forwards.Add(fwd);
        fwd.Start();
        return ("127.0.0.1", (int)fwd.BoundPort);
    }

    /// <summary>
    /// The host key is always checked against the real server (hop.Host / hop.Port),
    /// even when the connection goes through a tunnel, so a tunnel cannot hide a fake server.
    /// </summary>
    T Track<T>(T client, SessionEntry hop) where T : BaseClient
    {
        client.HostKeyReceived += (_, e) =>
            e.CanTrust = VerifyHostKey?.Invoke(hop.Host, hop.Port, e.HostKeyName, e.FingerPrintSHA256) ?? false;
        client.ErrorOccurred += (_, e) => Error?.Invoke(e.Exception?.Message);
        client.KeepAliveInterval = KeepAlive;
        lock (_lock)
        {
            if (_disposed) { client.Dispose(); throw new ObjectDisposedException(nameof(SshRoute)); }
            _clients.Add(client);
        }
        return client;
    }

    ConnectionInfo BuildInfo(string connectHost, int connectPort, SessionEntry hop, string user, string? password, PrivateKeyFile? key, bool first)
    {
        var methods = new List<AuthenticationMethod>();

        if (key != null)
            methods.Add(new PrivateKeyAuthenticationMethod(user, key));
        else if (hop.UseAgent && AppData.Settings.AutoKeys)
        {
            // No key file: the SSH agent's keys (OpenSSH agent / Pageant) and ~/.ssh/id_* first, like the ssh command.
            var autoKeys = SshAgent.AutoKeys();
            if (autoKeys.Count > 0)
                methods.Add(new PrivateKeyAuthenticationMethod(user, autoKeys.ToArray()));
        }

        // The password: given up front, or asked only when the server gets to it (after the agent keys).
        string? Password()
        {
            if (!string.IsNullOrEmpty(password)) return password;
            if (key != null || AskPassword == null) return null;
            lock (AskedPasswords)
                if (AskedPasswords.TryGetValue(hop.Id, out var asked)) return asked;
            var typed = AskPassword(hop, user);
            if (!string.IsNullOrEmpty(typed))
                lock (AskedPasswords) AskedPasswords[hop.Id] = typed;
            return typed;
        }

        if (!string.IsNullOrEmpty(password))
            methods.Add(new PasswordAuthenticationMethod(user, password));
        else if (key == null && AskPassword != null)
            methods.Add(new LazyPasswordAuthenticationMethod(user, Password));

        // Keyboard-interactive: used by PAM / 2FA (e.g. privacyIDEA OTP prompts).
        var kbd = new KeyboardInteractiveAuthenticationMethod(user);
        bool passwordUsed = false;
        kbd.AuthenticationPrompt += (_, e) =>
        {
            foreach (var p in e.Prompts)
            {
                if (!passwordUsed && p.Request.Contains("password", StringComparison.OrdinalIgnoreCase) &&
                    Password() is { Length: > 0 } pw)
                {
                    p.Response = pw;
                    passwordUsed = true;
                }
                else
                {
                    p.Response = AskPrompt?.Invoke(hop.Name, p.Request.Trim(), p.IsEchoed) ?? "";
                }
            }
        };
        methods.Add(kbd);

        // Only the first connection leaves this PC directly; the others go through tunnels.
        ConnectionInfo info;
        if (first && hop.ProxyType != ProxyKind.None && !string.IsNullOrWhiteSpace(hop.ProxyHost))
        {
            var type = hop.ProxyType switch
            {
                ProxyKind.Http => ProxyTypes.Http,
                ProxyKind.Socks4 => ProxyTypes.Socks4,
                _ => ProxyTypes.Socks5
            };
            info = new ConnectionInfo(connectHost, connectPort, user, type, hop.ProxyHost.Trim(), hop.ProxyPort,
                string.IsNullOrWhiteSpace(hop.ProxyUser) ? null : hop.ProxyUser.Trim(),
                Secrets.Unprotect(hop.ProtectedProxyPassword),
                methods.ToArray())
            {
                Timeout = TimeSpan.FromSeconds(15)
            };
        }
        else
        {
            info = new ConnectionInfo(connectHost, connectPort, user, methods.ToArray())
            {
                Timeout = TimeSpan.FromSeconds(15)
            };
        }
        if (!hop.LegacyAlgorithms) DropWeakAlgorithms(info);
        return info;
    }

    /// <summary>
    /// The weakest algorithms are not offered (1024-bit DH group 1, 3DES). The strongest common one is
    /// chosen anyway, so this only matters for very old devices: those need "old device" in the session.
    /// </summary>
    public static readonly string[] WeakKex = { "diffie-hellman-group1-sha1" };
    public static readonly string[] WeakCiphers = { "3des-cbc" };

    static void DropWeakAlgorithms(ConnectionInfo info)
    {
        foreach (var k in WeakKex) info.KeyExchangeAlgorithms.Remove(k);
        foreach (var c in WeakCiphers) info.Encryptions.Remove(c);
    }

    public void Dispose()
    {
        BaseClient[] clients;
        ForwardedPortLocal[] forwards;
        lock (_lock)
        {
            _disposed = true;
            clients = _clients.ToArray();
            forwards = _forwards.ToArray();
            _clients.Clear();
            _forwards.Clear();
        }
        // Target first, then the tunnels, then the jump hosts from the inside out.
        for (int i = clients.Length - 1; i >= 0; i--)
        {
            if (i == clients.Length - 1) StopForwards(forwards);
            try { if (clients[i].IsConnected) clients[i].Disconnect(); } catch { }
            try { clients[i].Dispose(); } catch { }
        }
        if (clients.Length == 0) StopForwards(forwards);
    }

    static void StopForwards(ForwardedPortLocal[] forwards)
    {
        foreach (var f in forwards)
        {
            try { f.Stop(); } catch { }
            try { f.Dispose(); } catch { }
        }
    }
}
