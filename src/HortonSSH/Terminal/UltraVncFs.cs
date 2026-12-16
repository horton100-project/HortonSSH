using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using HortonSSH.Services;
using HortonSSH.Views;

namespace HortonSSH.Terminal;

/// <summary>
/// Opens the file transfer connection of a VNC tab without SSH: reads which security types the server
/// offers and picks the matching implementation (TightVNC 2.x: type 16; UltraVNC: types 17 / 117).
/// </summary>
public static class VncFiles
{
    public static IRemoteFs Connect(string host, int port, Func<string?> getPassword)
    {
        var tcp = new TcpClient { NoDelay = true };
        try
        {
            try { tcp.ConnectAsync(host, port).WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult(); }
            catch (TimeoutException) { throw new TimeoutException(Loc.T("Vnc_Timeout")); }
            var ns = tcp.GetStream();
            ns.ReadTimeout = ns.WriteTimeout = 15000;

            var ver = Encoding.ASCII.GetString(ReadExact(ns, 12));
            if (!ver.StartsWith("RFB ") || !int.TryParse(ver.AsSpan(4, 3), out var major) || !int.TryParse(ver.AsSpan(8, 3), out var minor))
                throw new IOException("not a VNC server");
            // TightVNC's and UltraVNC's own messages come with RFB 3.7 / 3.8.
            if (major != 3 || minor < 7) throw new NotSupportedException(Loc.T("VncFt_NotSupported"));
            bool v38 = minor >= 8;
            ns.Write(Encoding.ASCII.GetBytes(v38 ? "RFB 003.008\n" : "RFB 003.007\n"));

            int n = ReadExact(ns, 1)[0];
            if (n == 0) throw new IOException(ReadReason(ns));
            var types = ReadExact(ns, n);
            VncLog.Write($"file transfer: server {ver.Trim()}, security types {string.Join(",", types)}");

            if (types.Contains((byte)16))
            {
                ns.WriteByte(16);
                var tight = new TightVncFs(tcp);
                tight.Start(v38, getPassword);
                return tight;
            }
            if (types.Contains((byte)17) || types.Contains((byte)117))
            {
                // UltraVNC: classic VNC password (MS-Logon only servers are not supported here)
                byte st = types.Contains((byte)2) ? (byte)2 : types.Contains((byte)1) ? (byte)1 : (byte)0;
                if (st == 0) throw new NotSupportedException(Loc.T("VncFt_UltraAuth"));
                var ultra = new UltraVncFs(tcp);
                ultra.Start(v38, st, getPassword);
                return ultra;
            }
            throw new NotSupportedException(Loc.T("VncFt_NotSupported"));
        }
        catch
        {
            tcp.Dispose();
            throw;
        }
    }

    internal static byte[] ReadExact(Stream s, int n)
    {
        var b = new byte[n];
        int o = 0;
        while (o < n)
        {
            int r = s.Read(b, o, n - o);
            if (r <= 0) throw new IOException(Loc.T("VncFt_Lost"));
            o += r;
        }
        return b;
    }

    internal static uint BE32(byte[] b, int o) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);
    internal static byte[] BE(uint v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];

    internal static string ReadReason(Stream s)
    {
        var len = BE32(ReadExact(s, 4), 0);
        return len is > 0 and < 65536 ? Encoding.UTF8.GetString(ReadExact(s, (int)len)) : "";
    }

    /// <summary>Classic VNC password login: the challenge encrypted with DES, the password's bits mirrored as the key.</summary>
    internal static byte[] VncAuthResponse(string password, byte[] challenge)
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
}

/// <summary>
/// The file transfer of UltraVNC servers (Windows), over a second, shared VNC connection.
///
/// Protocol: UltraVNC rfb/rfbproto.h and winvnc/vncclient.cpp (GPL). Message type 7: UINT8 contentType,
/// UINT16 contentParam (in the sender's own byte order: little-endian on Windows!), UINT32 size and
/// UINT32 length (big-endian), then length bytes. Paths are Windows paths in UTF-8 ("C:\Users\x\").
/// Permission is asked like UltraVNC's own viewer does (AbortFileTransfer with the protocol version).
/// Files go in 32 KB packets, zlib-compressed when that is smaller.
/// Tried against an UltraVNC server with tools/VncProbe before it was built in.
/// </summary>
public sealed class UltraVncFs : IRemoteFs
{
    const byte FileTransfer = 7;
    const byte DirContentRequest = 1, DirPacket = 2, FileTransferRequest = 3, FileHeader = 4, FilePacket = 5,
               EndOfFile = 6, AbortFileTransfer = 7, FileTransferOffer = 8, FileAcceptHeader = 9,
               Command = 10, CommandReturn = 11, FileTransferAccess = 14, SessionStart = 15, SessionEnd = 16;
    const ushort RDirContent = 1, RDrivesList = 2, UnicodeFlag = 0x8000;
    const ushort ADirectory = 1, AFile = 2, ADrivesList = 3, ADirInaccessible = 18;
    const ushort CDirCreate = 1, CFileDelete = 4, CFileRename = 5;
    const int Block = 32768;

    readonly TcpClient _tcp;
    readonly NetworkStream _ns;
    readonly object _lock = new();
    bool _broken;

    public string Home { get; private set; } = "/";
    public bool IsConnected => !_broken && _tcp.Connected;
    public bool IsEncrypted => false;
    public bool CanChmod => false;
    public void Chmod(string path, int mode) => throw new NotSupportedException();
    public event Action<string>? Error;

    sealed class FtRefused(string message) : Exception(message);

    record struct Msg(byte Type, ushort Param, uint Size, byte[] Data, uint Size2);

    internal UltraVncFs(TcpClient tcp)
    {
        _tcp = tcp;
        _ns = tcp.GetStream();
    }

    /// <summary>After the server's security types were read: log in, ask for the file transfer permission.</summary>
    internal void Start(bool v38, byte securityType, Func<string?> getPassword)
    {
        _ns.WriteByte(securityType);
        if (securityType == 2)
        {
            var challenge = VncFiles.ReadExact(_ns, 16);
            var pw = getPassword() ?? throw new OperationCanceledException(Loc.T("Conn_Cancelled"));
            _ns.Write(VncFiles.VncAuthResponse(pw, challenge));
        }
        if (v38 || securityType != 1)
        {
            if (VncFiles.BE32(VncFiles.ReadExact(_ns, 4), 0) != 0)
            {
                var why = v38 ? VncFiles.ReadReason(_ns) : "";
                throw new UnauthorizedAccessException(Loc.T("Vnc_AuthFailed") + (why.Length > 0 ? " (" + why + ")" : ""));
            }
        }
        _ns.WriteByte(1); // shared: the viewer's own connection stays
        var init = VncFiles.ReadExact(_ns, 24);
        VncFiles.ReadExact(_ns, (int)VncFiles.BE32(init, 20)); // desktop name

        // SetEncodings: only the "file transfer protocol version" pseudo-encoding (the server then tells its version)
        _ns.Write([2, 0, 0, 1, .. VncFiles.BE(0xFFFF8002)]);
        // Permission: answered with FileTransferAccess, size 1 = allowed
        Send(AbortFileTransfer, 3);
        var access = Wait(m => m.Type == FileTransferAccess);
        if (access.Size != 1) throw new NotSupportedException(Loc.T("VncFt_UltraOff"));
        Send(SessionStart, 0);
        _ns.ReadTimeout = _ns.WriteTimeout = 60000;
        VncLog.Write("file transfer: UltraVNC connection ready");

        try
        {
            var desk = DesktopFolders();
            if (desk.Count == 1)
            {
                // The user's folder (C:\Users\x) if the desktop is under it, otherwise the desktop
                var parts = desk[0].Split('/', StringSplitOptions.RemoveEmptyEntries);
                Home = parts.Length >= 3 && parts[1].Equals("Users", StringComparison.OrdinalIgnoreCase)
                    ? "/" + string.Join("/", parts.Take(3)) : desk[0];
            }
        }
        catch (FtRefused) { }
    }

    // ---------- paths: "/C:/Users/x" <-> "C:\Users\x" ----------

    static string ToWin(string path) => path.Trim('/').Replace('/', '\\');

    static string FromWin(string win)
    {
        var p = win.Replace('\\', '/').TrimEnd('/');
        return "/" + p;
    }

    static string Join(string dir, string name) => dir.EndsWith('/') ? dir + name : dir + "/" + name;

    // ---------- IRemoteFs ----------

    public List<RemoteItem> List(string path)
    {
        lock (_lock)
        {
            var items = new List<RemoteItem>();
            if (path.Trim('/').Length == 0)
            {
                // Drives: "C:l\0D:c\0..." (letter, colon, type)
                Send(DirContentRequest, RDrivesList);
                var d = Wait(m => m.Type == DirPacket && (m.Param & 0x7FFF) == ADrivesList);
                foreach (var drive in Encoding.ASCII.GetString(d.Data).Split('\0', StringSplitOptions.RemoveEmptyEntries))
                    if (drive.Length >= 2)
                        items.Add(new RemoteItem { Name = drive[..2], FullName = "/" + drive[..2], IsDir = true });
                return items;
            }
            ListWin(ToWin(path) + "\\", path, items);
            return items;
        }
    }

    /// <summary>One folder: a header packet (the folder's name), then one packet per entry, then an empty packet.</summary>
    string ListWin(string winDir, string? panelDir, List<RemoteItem>? items)
    {
        Send(DirContentRequest, (ushort)(RDirContent | UnicodeFlag), Encoding.UTF8.GetBytes(winDir));
        var head = Wait(m => m.Type == DirPacket);
        if ((head.Param & 0x7FFF) == ADirInaccessible || (head.Param == 0 && head.Data.Length == 0))
            throw new FtRefused(Loc.T("VncFt_NoAccess", winDir));
        var resolved = Encoding.UTF8.GetString(head.Data);
        panelDir ??= FromWin(resolved);
        while (true)
        {
            var m = Wait(x => x.Type == DirPacket);
            if (m.Data.Length == 0) break; // end of the list
            bool unicode = (m.Param & UnicodeFlag) != 0;
            bool dir = (m.Param & 0x7FFF) == ADirectory;
            // WIN32_FIND_DATA(W), cut after the name: attributes, 3 FILETIMEs, size high / low, 2 reserved, name
            if (m.Data.Length < 45) continue;
            var name = unicode ? ReadUtf16Z(m.Data, 44) : ReadAnsiZ(m.Data, 44);
            if (name is "." or ".." || name.Length == 0) continue;
            long size = (long)((ulong)BitConverter.ToUInt32(m.Data, 28) << 32 | BitConverter.ToUInt32(m.Data, 32));
            DateTime when;
            try { when = DateTime.FromFileTimeUtc(BitConverter.ToInt64(m.Data, 20)).ToLocalTime(); } catch { when = DateTime.MinValue; }
            // Reparse points (junctions, symbolic links) are shown as links: not followed when downloading folders
            bool link = (BitConverter.ToUInt32(m.Data, 0) & 0x400) != 0;
            items?.Add(new RemoteItem
            {
                Name = name,
                FullName = Join(panelDir, name),
                IsDir = dir,
                IsLink = link,
                Length = dir ? 0 : size,
                Modified = when
            });
        }
        return resolved;
    }

    static string ReadUtf16Z(byte[] d, int o)
    {
        int end = o;
        while (end + 1 < d.Length && (d[end] != 0 || d[end + 1] != 0)) end += 2;
        return Encoding.Unicode.GetString(d, o, end - o);
    }

    static string ReadAnsiZ(byte[] d, int o)
    {
        int end = Array.IndexOf(d, (byte)0, o);
        if (end < 0) end = d.Length;
        return Encoding.Latin1.GetString(d, o, end - o);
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

    public void CreateDirectory(string path) => Cmd(CDirCreate, ToWin(CheckName(path)));
    public void DeleteFile(string path) => Cmd(CFileDelete, ToWin(path));
    public void DeleteDirectory(string path) => Cmd(CFileDelete, ToWin(path));
    public void Rename(string from, string to) => Cmd(CFileRename, ToWin(from) + "*" + ToWin(CheckName(to)));

    /// <summary>
    /// Names the server treats specially: "!UVNCDIR-..." is unzipped into a folder when it arrives,
    /// "!UVNCPFT-..." is its own half-received file. Such a name is refused here.
    /// </summary>
    static string CheckName(string path)
    {
        var name = path.TrimEnd('/');
        name = name[(name.LastIndexOf('/') + 1)..];
        if (name.StartsWith("!UVNCDIR-", StringComparison.OrdinalIgnoreCase) || name.StartsWith("!UVNCPFT-", StringComparison.OrdinalIgnoreCase))
            throw new FtRefused(Loc.T("VncFt_ReservedName", name));
        return path;
    }

    void Cmd(ushort command, string arg)
    {
        lock (_lock)
        {
            Send(Command, command, Encoding.UTF8.GetBytes(arg));
            var r = Wait(m => m.Type == CommandReturn);
            if (r.Size != 0) throw new FtRefused(Loc.T("VncFt_CmdFailed", arg));
        }
    }

    public void Upload(Stream source, string remote, Action<ulong> progress)
    {
        lock (_lock)
        {
            long total;
            try { total = source.Length; } catch (NotSupportedException) { total = 0; }
            // The server cuts the name at its last comma (for the time): always give the time, so a comma
            // in the file name stays.
            var name = ToWin(CheckName(remote)) + "," + DateTime.UtcNow.ToString("MM/dd/yyyy HH:mm", CultureInfo.InvariantCulture);
            var nb = Encoding.UTF8.GetBytes(name);
            Send(FileTransferOffer, 0, nb, (uint)total, VncFiles.BE((uint)((ulong)total >> 32)));
            var accept = Wait(m => m.Type == FileAcceptHeader); // (checksums of an existing file before it are skipped)
            if (accept.Size == 0xFFFFFFFF) throw new FtRefused(Loc.T("VncFt_UploadRefused", ToWin(remote)));

            var buf = new byte[Block];
            ulong done = 0;
            try
            {
                int n;
                while ((n = ReadFull(source, buf)) > 0)
                {
                    var packed = Deflate(buf, n);
                    if (packed.Length < n) Send(FilePacket, 0, packed, 1);
                    else Send(FilePacket, 0, buf.AsSpan(0, n).ToArray(), 0);
                    done += (ulong)n;
                    progress(done);
                }
            }
            catch (Exception) when (!_broken)
            {
                // Stopped (cancel, local read error): the server drops its half file
                try { Send(AbortFileTransfer, 0); } catch { }
                throw;
            }
            Send(EndOfFile, 0);
        }
    }

    public void Download(string remote, Stream target, Action<ulong> progress)
    {
        lock (_lock)
        {
            Send(FileTransferRequest, 0, Encoding.UTF8.GetBytes(ToWin(remote)), 1); // size 1 = compression welcome
            var head = Wait(m => m.Type == FileHeader);
            if (head.Size == 0xFFFFFFFF && head.Size2 == 0xFFFFFFFF)
                throw new FtRefused(Loc.T("VncFt_DownloadRefused", ToWin(remote)));
            Send(FileHeader, 0); // go
            ulong done = 0;
            try
            {
                while (true)
                {
                    var m = Wait(x => x.Type is FilePacket or EndOfFile or AbortFileTransfer);
                    if (m.Type == EndOfFile) return;
                    if (m.Type == AbortFileTransfer) throw new FtRefused(Loc.T("VncFt_DownloadRefused", ToWin(remote)));
                    if (m.Size == 2) throw new InvalidDataException("unexpected delta packet"); // only after checksums, which are never sent
                    var data = m.Size == 1 ? Inflate(m.Data) : m.Data;
                    target.Write(data, 0, data.Length);
                    done += (ulong)data.Length;
                    progress(done);
                }
            }
            catch (Exception) when (!_broken)
            {
                // Stopped here (cancel, local write error): tell the server, then read what it still sends
                try
                {
                    Send(AbortFileTransfer, 0);
                    Wait(x => x.Type is EndOfFile or AbortFileTransfer, 10000);
                }
                catch { }
                throw;
            }
        }
    }

    public List<string> DesktopFolders()
    {
        lock (_lock)
        {
            // "Desktop" is a special name: the server answers with the logged in user's desktop folder
            try { return new() { FromWin(ListWin("Desktop", null, null)) }; }
            catch (FtRefused) { return new(); }
        }
    }

    public void Dispose()
    {
        // Polite goodbye only if no other work is waiting on the server (Cancel closes a stuck connection)
        if (!_broken && Monitor.TryEnter(_lock))
        {
            try { Send(SessionEnd, 0); } catch { }
            finally { Monitor.Exit(_lock); }
        }
        _broken = true;
        try { _tcp.Dispose(); } catch { }
    }

    // ---------- messages ----------

    void Send(byte contentType, ushort param, byte[]? data = null, uint size = 0, byte[]? after = null)
    {
        data ??= Array.Empty<byte>();
        byte[] msg =
        [
            FileTransfer, contentType, (byte)param, (byte)(param >> 8), // contentParam little-endian (UltraVNC)
            .. VncFiles.BE(size), .. VncFiles.BE((uint)data.Length), .. data, .. (after ?? Array.Empty<byte>())
        ];
        Io(() => _ns.Write(msg));
    }

    /// <summary>Reads server messages until one matches (others, e.g. the protocol version, are skipped).</summary>
    Msg Wait(Func<Msg, bool> match, int timeoutMs = 0)
    {
        var old = _ns.ReadTimeout;
        if (timeoutMs > 0) _ns.ReadTimeout = timeoutMs;
        try
        {
            while (true)
            {
                var m = Io(ReadMsg);
                if (match(m)) return m;
            }
        }
        finally { if (timeoutMs > 0) _ns.ReadTimeout = old; }
    }

    Msg ReadMsg()
    {
        while (true)
        {
            byte t = VncFiles.ReadExact(_ns, 1)[0];
            switch (t)
            {
                case FileTransfer:
                {
                    var h = VncFiles.ReadExact(_ns, 11);
                    ushort param = (ushort)(h[1] | h[2] << 8);
                    uint size = VncFiles.BE32(h, 3), len = VncFiles.BE32(h, 7);
                    // Packets are 32 KB, folder entries a few hundred bytes; checksums of a huge file a few MB
                    if (len > 16 * 1024 * 1024) throw new InvalidDataException("file transfer message too large");
                    var data = VncFiles.ReadExact(_ns, (int)len);
                    uint size2 = h[0] == FileHeader ? VncFiles.BE32(VncFiles.ReadExact(_ns, 4), 0) : 0; // size high after the name
                    return new Msg(h[0], param, size, data, size2);
                }
                case 2: continue;                                     // bell
                case 3:                                               // clipboard (negative length: extended)
                {
                    VncFiles.ReadExact(_ns, 3);
                    int len = Math.Abs((int)VncFiles.BE32(VncFiles.ReadExact(_ns, 4), 0));
                    VncFiles.ReadExact(_ns, len);
                    continue;
                }
                case 11:                                              // text chat
                {
                    VncFiles.ReadExact(_ns, 3);
                    uint len = VncFiles.BE32(VncFiles.ReadExact(_ns, 4), 0);
                    if (len < 0xFFFFFFF0u) VncFiles.ReadExact(_ns, (int)Math.Min(len, 4096));
                    continue;
                }
                case 13: continue;                                    // keep-alive
                default: throw new InvalidDataException($"unexpected VNC message {t}");
            }
        }
    }

    /// <summary>Runs a socket step; a broken connection is reported once (Error).</summary>
    T Io<T>(Func<T> step)
    {
        if (_broken) throw new IOException(Loc.T("VncFt_Lost"));
        try { return step(); }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or InvalidDataException)
        {
            Broken(ex);
            throw;
        }
    }

    void Io(Action step) => Io(() => { step(); return 0; });

    void Broken(Exception ex)
    {
        if (_broken) return;
        _broken = true;
        VncLog.Write("file transfer: connection lost: " + ex.Message);
        Error?.Invoke(ex.Message);
    }

    static byte[] Deflate(byte[] buf, int n)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Fastest, leaveOpen: true)) z.Write(buf, 0, n);
        return ms.ToArray();
    }

    /// <summary>One packet, at most 32 KB once unpacked (more: a "zip bomb", not a real packet).</summary>
    static byte[] Inflate(byte[] data)
    {
        using var z = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
        var buf = new byte[Block + 1];
        int n = 0, r;
        while (n < buf.Length && (r = z.Read(buf, n, buf.Length - n)) > 0) n += r;
        if (n > Block) throw new InvalidDataException("file packet too large");
        return buf.AsSpan(0, n).ToArray();
    }

    static int ReadFull(Stream s, byte[] buf)
    {
        int o = 0, r;
        while (o < buf.Length && (r = s.Read(buf, o, buf.Length - o)) > 0) o += r;
        return o;
    }
}
