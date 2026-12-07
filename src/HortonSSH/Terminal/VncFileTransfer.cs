using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using HortonSSH.Services;
using HortonSSH.Views;

namespace HortonSSH.Terminal;

/// <summary>
/// The file transfer of TightVNC 2.x servers, over a second VNC connection of its own (shared, so the
/// picture's connection stays; no picture is asked for on this one). No SSH needed, only the VNC port.
///
/// Protocol: TightVNC 2.8 ft-common/FTMessage.h (GPL, by GlavSoft). After the TightVNC security type (16)
/// the server lists the extra messages it knows; file transfer messages are a UINT32 id (0xFC0001xx)
/// and a body. Strings: UINT32 size + UTF-8 bytes (with a closing 0). Paths: "/" = list of drives,
/// "/C:/Users/x" (no closing slash). Numbers big-endian. Times: milliseconds since 1970.
/// Tried against a TightVNC 2.x server with tools/VncProbe before it was built in.
/// </summary>
public sealed class TightVncFs : IRemoteFs
{
    const uint FileListRequest = 0xFC000102, FileListReply = 0xFC000103;
    const uint UploadStartRequest = 0xFC000106, UploadStartReply = 0xFC000107;
    const uint UploadDataRequest = 0xFC000108, UploadDataReply = 0xFC000109;
    const uint UploadEndRequest = 0xFC00010A, UploadEndReply = 0xFC00010B;
    const uint DownloadStartRequest = 0xFC00010C, DownloadStartReply = 0xFC00010D;
    const uint DownloadDataRequest = 0xFC00010E, DownloadDataReply = 0xFC00010F, DownloadEndReply = 0xFC000110;
    const uint MkdirRequest = 0xFC000111, MkdirReply = 0xFC000112;
    const uint RemoveRequest = 0xFC000113, RemoveReply = 0xFC000114;
    const uint RenameRequest = 0xFC000115, RenameReply = 0xFC000116;
    const uint LastRequestFailed = 0xFC000119;
    const int Chunk = 64 * 1024;

    readonly TcpClient _tcp;
    readonly NetworkStream _ns;
    readonly object _lock = new();
    bool _broken;

    public string Home { get; private set; } = "/";
    public bool IsConnected => !_broken && _tcp.Connected;
    public event Action<string>? Error;

    /// <summary>The server refused one request (the connection is still fine): its message.</summary>
    sealed class FtRefused(string message) : Exception(message);

    TightVncFs(TcpClient tcp)
    {
        _tcp = tcp;
        _ns = tcp.GetStream();
    }

    /// <summary>
    /// Connects and logs in like a viewer. <paramref name="getPassword"/> is called only when the server
    /// asks for a password (null = cancelled). Throws NotSupportedException when the server has no
    /// TightVNC file transfer. Blocking.
    /// </summary>
    public static TightVncFs Connect(string host, int port, Func<string?> getPassword)
    {
        var tcp = new TcpClient { NoDelay = true };
        try
        {
            try { tcp.ConnectAsync(host, port).WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult(); }
            catch (TimeoutException) { throw new TimeoutException(Loc.T("Vnc_Timeout")); }
            var fs = new TightVncFs(tcp);
            fs.Handshake(getPassword);
            VncLog.Write("file transfer: TightVNC connection ready");
            try { fs.Home = fs.UserFolders() is { Count: 1 } u ? u[0] : "/"; } catch (FtRefused) { }
            return fs;
        }
        catch
        {
            tcp.Dispose();
            throw;
        }
    }

    void Handshake(Func<string?> getPassword)
    {
        _ns.ReadTimeout = _ns.WriteTimeout = 15000;
        var ver = Encoding.ASCII.GetString(Read(12));
        if (!ver.StartsWith("RFB ") || !int.TryParse(ver.AsSpan(4, 3), out var major) || !int.TryParse(ver.AsSpan(8, 3), out var minor))
            throw new IOException("not a VNC server");
        VncLog.Write("file transfer: server " + ver.Trim());
        // TightVNC's own messages need its security type, which comes with RFB 3.7 / 3.8.
        if (major != 3 || minor < 7) throw new NotSupportedException(Loc.T("VncFt_NotSupported"));
        bool v38 = minor >= 8;
        _ns.Write(Encoding.ASCII.GetBytes(v38 ? "RFB 003.008\n" : "RFB 003.007\n"));

        int n = Read(1)[0];
        if (n == 0) throw new IOException(ReadReason());
        var types = Read(n);
        if (!types.Contains((byte)16)) throw new NotSupportedException(Loc.T("VncFt_NotSupported"));
        _ns.WriteByte(16);

        uint tunnels = U32();
        if (tunnels > 0)
        {
            Read(16 * (int)tunnels);
            _ns.Write(BE(0)); // NOTUNNEL
        }
        uint nAuth = U32();
        var codes = new List<uint>();
        for (int i = 0; i < nAuth; i++) codes.Add(BE32(Read(16), 0));
        if (nAuth > 0)
        {
            uint a = codes.Contains(1) ? 1u : codes.Contains(2) ? 2u : throw new NotSupportedException(Loc.T("VncFt_NotSupported"));
            _ns.Write(BE(a));
            if (a == 2)
            {
                var challenge = Read(16);
                var pw = getPassword() ?? throw new OperationCanceledException(Loc.T("Conn_Cancelled"));
                _ns.Write(VncAuthResponse(pw, challenge));
            }
        }
        if (U32() != 0)
        {
            var why = v38 ? ReadReason() : "";
            throw new UnauthorizedAccessException(Loc.T("Vnc_AuthFailed") + (why.Length > 0 ? " (" + why + ")" : ""));
        }

        _ns.WriteByte(1); // shared: the viewer's own connection stays
        var init = Read(24);
        Read((int)BE32(init, 20)); // desktop name
        int nServer = U16(), nClient = U16(), nEnc = U16();
        U16();
        Read(16 * nServer);
        var client = new HashSet<uint>();
        for (int i = 0; i < nClient; i++) client.Add(BE32(Read(16), 0));
        Read(16 * nEnc);
        if (!client.Contains(FileListRequest) || !client.Contains(UploadStartRequest))
            throw new NotSupportedException(Loc.T("VncFt_NotSupported"));
        _ns.ReadTimeout = _ns.WriteTimeout = 60000;
    }

    string ReadReason()
    {
        var len = U32();
        return len is > 0 and < 65536 ? Encoding.UTF8.GetString(Read((int)len)) : "";
    }

    /// <summary>Classic VNC password login: the challenge encrypted with DES, the password's bits mirrored as the key.</summary>
    static byte[] VncAuthResponse(string password, byte[] challenge)
    {
        var key = new byte[8];
        var pb = Encoding.Latin1.GetBytes(password);
        for (int i = 0; i < 8 && i < pb.Length; i++)
        {
            byte b = pb[i], r = 0;
            for (int k = 0; k < 8; k++) if ((b & (1 << k)) != 0) r |= (byte)(1 << (7 - k));
            key[i] = r;
        }
#pragma warning disable SYSLIB0021, CA5351 // DES is what VNC password login is
        using var des = DES.Create();
#pragma warning restore SYSLIB0021, CA5351
        des.Key = key;
        return des.EncryptEcb(challenge, PaddingMode.None);
    }

    // ---------- IRemoteFs ----------

    public List<RemoteItem> List(string path)
    {
        var body = Call([.. BE(FileListRequest), 0, .. Str(path)], FileListReply);
        // UINT8 compression (0), UINT32 size, UINT32 size, then: UINT32 count,
        // { UINT64 size, UINT64 modified, UINT16 flags (1 = folder), string name }
        int o = 9;
        uint count = BE32(body, o); o += 4;
        var items = new List<RemoteItem>((int)Math.Min(count, 100000));
        for (int i = 0; i < count; i++)
        {
            long size = (long)BE64(body, o); o += 8;
            long modified = (long)BE64(body, o); o += 8;
            int flags = body[o] << 8 | body[o + 1]; o += 2;
            int len = (int)BE32(body, o); o += 4;
            var name = Encoding.UTF8.GetString(body, o, len).TrimEnd('\0'); o += len;
            DateTime when;
            try { when = DateTimeOffset.FromUnixTimeMilliseconds(modified).LocalDateTime; } catch { when = DateTime.MinValue; }
            bool dir = (flags & 1) != 0;
            items.Add(new RemoteItem
            {
                Name = name,
                FullName = Join(path, name),
                IsDir = dir,
                Length = dir ? 0 : size,
                Modified = when
            });
        }
        return items;
    }

    public bool Exists(string path)
    {
        var p = path.TrimEnd('/');
        if (p.Length == 0) return true;
        var i = p.LastIndexOf('/');
        var parent = i <= 0 ? "/" : p[..i];
        var name = p[(i + 1)..];
        try { return List(parent).Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)); }
        catch (FtRefused) { return false; }
    }

    public void CreateDirectory(string path) => Call([.. BE(MkdirRequest), .. Str(path)], MkdirReply);
    public void DeleteFile(string path) => Call([.. BE(RemoveRequest), .. Str(path)], RemoveReply);
    public void DeleteDirectory(string path) => Call([.. BE(RemoveRequest), .. Str(path)], RemoveReply);
    public void Rename(string from, string to) => Call([.. BE(RenameRequest), .. Str(from), .. Str(to)], RenameReply);

    public void Upload(Stream source, string remote, Action<ulong> progress)
    {
        lock (_lock)
        {
            Call([.. BE(UploadStartRequest), .. Str(remote), 1, .. BE64(0)], UploadStartReply); // 1 = overwrite
            var buf = new byte[Chunk];
            ulong done = 0;
            try
            {
                int n;
                while ((n = ReadFull(source, buf)) > 0)
                {
                    // UINT8 compression (0), UINT32 size, UINT32 size, data
                    Call([.. BE(UploadDataRequest), 0, .. BE((uint)n), .. BE((uint)n), .. buf.AsSpan(0, n)], UploadDataReply);
                    done += (ulong)n;
                    progress(done);
                }
            }
            catch (Exception) when (!_broken)
            {
                // Stopped (cancel, local read error): close the file on the server so it can be deleted.
                try { Call([.. BE(UploadEndRequest), .. BE16(0), .. BE64(NowMs())], UploadEndReply); } catch { }
                throw;
            }
            Call([.. BE(UploadEndRequest), .. BE16(0), .. BE64(NowMs())], UploadEndReply);
        }
    }

    public void Download(string remote, Stream target, Action<ulong> progress)
    {
        lock (_lock)
        {
            Call([.. BE(DownloadStartRequest), .. Str(remote), .. BE64(0)], DownloadStartReply);
            ulong done = 0;
            while (true)
            {
                var (id, body) = Exchange([.. BE(DownloadDataRequest), 0, .. BE(Chunk)]);
                if (id == DownloadEndReply) return;
                if (id != DownloadDataReply) throw Unexpected(id, body);
                int n = (int)BE32(body, 1);
                target.Write(body, 9, n);
                done += (ulong)n;
                progress(done);
            }
        }
    }

    public List<string> DesktopFolders()
    {
        var result = new List<string>();
        List<string> users;
        try { users = UserFolders(); } catch (FtRefused) { return result; }
        foreach (var u in users)
        {
            List<RemoteItem> inside;
            try { inside = List(u); } catch (FtRefused) { continue; } // no access to that profile
            string? desk = null;
            // A desktop moved into OneDrive ("OneDrive", "OneDrive - Company") is the one in use.
            foreach (var od in inside.Where(i => i.IsDir && i.Name.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    if (List(od.FullName).Any(i => i.IsDir && i.Name.Equals("Desktop", StringComparison.OrdinalIgnoreCase)))
                    { desk = od.FullName + "/Desktop"; break; }
                }
                catch (FtRefused) { }
            }
            desk ??= inside.FirstOrDefault(i => i.IsDir && i.Name.Equals("Desktop", StringComparison.OrdinalIgnoreCase))?.FullName;
            if (desk != null) result.Add(desk);
        }
        return result;
    }

    /// <summary>The profile folders of real users: C:\Users\x on Windows (not Public, Default, machine accounts), /home/x otherwise.</summary>
    List<string> UserFolders()
    {
        var root = List("/");
        if (root.Any(i => i.Name.Equals("C:", StringComparison.OrdinalIgnoreCase)))
        {
            string[] skip = { "All Users", "Default", "Default User", "Public", "defaultuser0", "WDAGUtilityAccount" };
            return List("/C:/Users")
                .Where(i => i.IsDir && !i.Name.EndsWith('$') && !skip.Contains(i.Name, StringComparer.OrdinalIgnoreCase))
                .Select(i => i.FullName).ToList();
        }
        if (root.Any(i => i.IsDir && i.Name == "home"))
            return List("/home").Where(i => i.IsDir).Select(i => i.FullName).ToList();
        return new();
    }

    public void Dispose()
    {
        _broken = true;
        try { _tcp.Dispose(); } catch { }
    }

    // ---------- messages ----------

    byte[] Call(byte[] request, uint expected)
    {
        var (id, body) = Exchange(request);
        if (id != expected) throw Unexpected(id, body);
        return body;
    }

    Exception Unexpected(uint id, byte[] body) => id == LastRequestFailed
        ? new FtRefused(Encoding.UTF8.GetString(body).TrimEnd('\0'))
        : new IOException($"unexpected file transfer reply 0x{id:X8}");

    /// <summary>Sends one request and reads its reply. A broken connection is reported once (Error).</summary>
    (uint Id, byte[] Body) Exchange(byte[] request)
    {
        lock (_lock)
        {
            if (_broken) throw new IOException(Loc.T("VncFt_Lost"));
            try
            {
                _ns.Write(request);
                return ReadReply();
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or InvalidDataException)
            {
                if (!_broken)
                {
                    _broken = true;
                    VncLog.Write("file transfer: connection lost: " + ex.Message);
                    Error?.Invoke(ex.Message);
                }
                throw;
            }
        }
    }

    (uint, byte[]) ReadReply()
    {
        while (true)
        {
            byte b = Read(1)[0];
            if (b == 2) continue;                                   // bell
            if (b == 3) { Read(3); Read((int)U32()); continue; }    // clipboard (Latin-1)
            if (b != 0xFC) throw new InvalidDataException($"unexpected VNC message {b}");
            var rest = Read(3);
            uint id = 0xFC000000u | (uint)(rest[0] << 16 | rest[1] << 8 | rest[2]);
            switch (id)
            {
                case FileListReply:
                case DownloadDataReply:
                {
                    var head = Read(9);                             // UINT8 level, UINT32 compressed, UINT32 size
                    if (head[0] != 0) throw new InvalidDataException("compressed reply (not asked for)");
                    var size = BE32(head, 1);
                    if (size > 256 * 1024 * 1024) throw new InvalidDataException("reply too large");
                    return (id, head.Concat(Read((int)size)).ToArray());
                }
                case DownloadEndReply: return (id, Read(9));        // UINT8 flags, UINT64 modified
                case 0xFC000101: return (id, Read(1));              // compression support
                case 0xFC000105: return (id, Read(16));             // MD5
                case 0xFC000118: return (id, Read(8));              // folder size
                case LastRequestFailed:
                {
                    var len = U32();
                    if (len > 65536) throw new InvalidDataException("error text too long");
                    return (id, Read((int)len));
                }
                case 0xFC000200: { var len = U32(); Read((int)len); continue; } // clipboard (UTF-8)
                case UploadStartReply: case UploadDataReply: case UploadEndReply:
                case DownloadStartReply: case MkdirReply: case RemoveReply: case RenameReply:
                    return (id, Array.Empty<byte>());
                default:
                    throw new InvalidDataException($"unknown TightVNC message 0x{id:X8}");
            }
        }
    }

    byte[] Read(int n)
    {
        var b = new byte[n];
        int o = 0;
        while (o < n)
        {
            int r = _ns.Read(b, o, n - o);
            if (r <= 0) throw new IOException(Loc.T("VncFt_Lost"));
            o += r;
        }
        return b;
    }

    uint U32() => BE32(Read(4), 0);
    int U16() { var b = Read(2); return b[0] << 8 | b[1]; }

    static int ReadFull(Stream s, byte[] buf)
    {
        int o = 0, r;
        while (o < buf.Length && (r = s.Read(buf, o, buf.Length - o)) > 0) o += r;
        return o;
    }

    static ulong NowMs() => (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    static string Join(string dir, string name) => dir.EndsWith('/') ? dir + name : dir + "/" + name;
    static uint BE32(byte[] b, int o) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);
    static ulong BE64(byte[] b, int o) => (ulong)BE32(b, o) << 32 | BE32(b, o + 4);
    static byte[] BE(uint v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];
    static byte[] BE16(ushort v) => [(byte)(v >> 8), (byte)v];
    static byte[] BE64(ulong v) => [.. BE((uint)(v >> 32)), .. BE((uint)v)];
    static byte[] Str(string s)
    {
        var b = Encoding.UTF8.GetBytes(s + "\0");
        return [.. BE((uint)b.Length), .. b];
    }
}
