// Horton SSH – VNC probe (developer tool).
// Connects to a VNC server like a viewer and writes down what it offers: protocol version, security types,
// TightVNC capabilities (server / client messages, encodings) and the answers to UltraVNC file transfer
// requests (drive list, one folder). With TightVNC 2.x it tries its file transfer for real: drive list,
// C:\Users, downloading C:\Windows\win.ini (read only). Sends no keyboard or mouse input and asks for
// no screen picture. Nothing is changed on the server, unless --upload <folder> is given: then a small
// horton-probe.txt is written into that remote folder (e.g. --upload "/C:/Users/David/Desktop").
// Output: the console and vnc-probe-<host>-<port>.txt.
//
//   dotnet run --project tools/VncProbe -- <host> [port=5900] [password] [--upload <remote folder>]
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

var argList = args.ToList();
string? uploadFolder = null;
var ui = argList.IndexOf("--upload");
if (ui >= 0 && ui + 1 < argList.Count) { uploadFolder = argList[ui + 1].TrimEnd('/'); argList.RemoveRange(ui, 2); }
if (argList.Count < 1)
{
    Console.WriteLine("Usage: dotnet run --project tools/VncProbe -- <host> [port=5900] [password] [--upload <remote folder>]");
    return 1;
}
var host = argList[0];
var port = argList.Count > 1 ? int.Parse(argList[1]) : 5900;
string? password = argList.Count > 2 ? argList[2] : null;

var report = new StringBuilder();
void P(string s) { Console.WriteLine(s); report.AppendLine(s); }
var reportPath = Path.Combine(Environment.CurrentDirectory, $"vnc-probe-{host.Replace(':', '_')}-{port}.txt");

P($"VNC probe {DateTime.Now:yyyy-MM-dd HH:mm:ss}  {host}:{port}");
int exit = 0;
try { exit = Probe(); }
catch (Exception ex) { P("ERROR: " + ex.GetType().Name + ": " + ex.Message); exit = 3; }
File.WriteAllText(reportPath, report.ToString(), new UTF8Encoding(true));
Console.WriteLine();
Console.WriteLine("Report: " + reportPath);
return exit;

int Probe()
{
    using var tc = new TcpClient { NoDelay = true };
    if (!tc.ConnectAsync(host, port).Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("no TCP connection in 10 s");
    var ns = tc.GetStream();
    ns.ReadTimeout = 10000;

    byte[] Read(int n)
    {
        var b = new byte[n];
        int o = 0;
        while (o < n)
        {
            int r = ns.Read(b, o, n - o);
            if (r <= 0) throw new EndOfStreamException($"the server closed the connection (wanted {n} bytes, got {o})");
            o += r;
        }
        return b;
    }
    uint U32() { var b = Read(4); return BE32(b, 0); }
    ushort U16() { var b = Read(2); return (ushort)(b[0] << 8 | b[1]); }
    byte U8() => Read(1)[0];
    void W(params byte[] b) => ns.Write(b);

    // --- protocol version
    var ver = Encoding.ASCII.GetString(Read(12)).TrimEnd('\n');
    P("Server version: " + ver);
    int major = int.Parse(ver.Substring(4, 3)), minor = int.Parse(ver.Substring(8, 3));
    // Answer with the server's own 3.x (UltraVNC decides about file transfer by it), otherwise 3.8.
    int useMinor = major == 3 && minor <= 8 ? minor : 8;
    W(Encoding.ASCII.GetBytes($"RFB 003.{useMinor:000}\n"));
    P($"Answered:       RFB 003.{useMinor:000}");

    // --- security
    uint chosen;
    if (useMinor >= 7)
    {
        int n = U8();
        if (n == 0) { P("Refused: " + Encoding.UTF8.GetString(Read((int)U32()))); return 2; }
        var types = Read(n);
        P("Security types: " + string.Join(", ", types.Select(t => TypeName(t))));
        byte pick = types.Contains((byte)16) ? (byte)16 : types.Contains((byte)2) ? (byte)2 : types.Contains((byte)1) ? (byte)1 : (byte)0;
        if (pick == 0) { P("None of these can be probed (1 None, 2 VNC password or 16 Tight is needed)."); return 2; }
        W(pick);
        chosen = pick;
        P("Chosen: " + TypeName(pick));
    }
    else
    {
        chosen = U32();
        P("Security type (3.3 style): " + TypeName(chosen));
        if (chosen == 0) { P("Refused: " + Encoding.UTF8.GetString(Read((int)U32()))); return 2; }
        if (chosen != 1 && chosen != 2) { P("This type cannot be probed."); return 2; }
    }

    bool tight = chosen == 16;
    bool needResult = useMinor >= 8 || chosen != 1;
    if (tight)
    {
        uint nt = U32();
        P($"Tight tunnel types: {nt}");
        for (int i = 0; i < nt; i++) P("  " + Cap(Read(16)));
        if (nt > 0) W(BE(0));
        uint na = U32();
        P($"Tight auth types: {na}");
        var codes = new List<uint>();
        for (int i = 0; i < na; i++) { var c = Read(16); codes.Add(BE32(c, 0)); P("  " + Cap(c)); }
        if (na > 0)
        {
            uint a = codes.Contains(2) ? 2u : codes.Contains(1) ? 1u : 0u;
            if (a == 0) { P("No usable Tight auth type (1 or 2)."); return 2; }
            W(BE(a));
            if (a == 2) VncAuth();
        }
    }
    else if (chosen == 2) VncAuth();

    if (needResult)
    {
        var r = U32();
        if (r != 0)
        {
            var why = useMinor >= 8 ? Encoding.UTF8.GetString(Read((int)U32())) : "";
            P($"Login FAILED ({r}) {why}");
            return 2;
        }
        P("Login OK");
    }

    // --- init
    W(1); // shared: do not throw out the other viewers
    var si = Read(24);
    int w = si[0] << 8 | si[1], h = si[2] << 8 | si[3];
    var name = Encoding.UTF8.GetString(Read((int)BE32(si, 20)));
    P($"Desktop: '{name}'  {w}x{h}");
    var clientMsgs = new HashSet<uint>();
    if (tight)
    {
        int nsm = U16(), ncm = U16(), nen = U16();
        U16();
        P($"Tight server messages ({nsm}):");
        for (int i = 0; i < nsm; i++) P("  " + Cap(Read(16)));
        P($"Tight client messages ({ncm}):");
        for (int i = 0; i < ncm; i++) { var c = Read(16); clientMsgs.Add(BE32(c, 0)); P("  " + Cap(c)); }
        P($"Tight encodings ({nen}):");
        for (int i = 0; i < nen; i++) P("  " + Cap(Read(16)));
    }

    if (clientMsgs.Contains(0xFC000102))
    {
        TightFileTransfer();
        P("");
        P("Done.");
        return 0;
    }

    // --- UltraVNC file transfer: ask for the drive list and the first drive's folder.
    // A server that does not know these messages usually just closes the connection: that is an answer too.
    P("");
    P("UltraVNC file transfer test:");
    var enc = new List<byte> { 2, 0 };
    enc.AddRange(BE16(2));
    enc.AddRange(BE(0));            // Raw
    enc.AddRange(BE(0xFFFF8002));   // pseudo-encoding: file transfer protocol version (UltraVNC)
    W(enc.ToArray());
    ReadMessages(1500, (ct, param, size, data) => { });                     // the server's file transfer version (17)
    // Permission, as UltraVNC's own viewer asks: AbortFileTransfer with the protocol version (3) as param.
    // Answer: FileTransferAccess (14), size 1 = allowed, -1 = not allowed.
    W(FT(7, 3, 0, Array.Empty<byte>()));
    int access = 0;
    ReadMessages(3000, (ct, param, size, data) => { if (ct == 14) access = (int)size; });
    P(access == 1 ? "  Permission: ALLOWED" : access == -1 ? "  Permission: REFUSED (file transfer off, view only, or no user logged in)" : "  Permission: no answer");
    W(FT(15, 0, 0, Array.Empty<byte>()));   // rfbFileTransferSessionStart
    W(FT(1, 2, 0, Array.Empty<byte>()));    // rfbDirContentRequest / rfbRDrivesList
    string? firstDrive = null;
    ReadMessages(4000, (ct, param, size, data) =>
    {
        if (ct == 2 && param == 3) // rfbDirPacket / rfbADrivesList: "C:l\0D:c\0..."
        {
            var drives = Encoding.Latin1.GetString(data).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            P("  Drives: " + string.Join("  ", drives));
            firstDrive = drives.Select(d => d.Length >= 2 ? d[..2] : d).FirstOrDefault(d => d.StartsWith("C", StringComparison.OrdinalIgnoreCase))
                         ?? drives.FirstOrDefault()?[..2];
        }
    });
    if (firstDrive != null)
    {
        var dir = Encoding.Latin1.GetBytes(firstDrive + "\\");
        W(FT(1, 1, 0, dir)); // rfbDirContentRequest / rfbRDirContent
        int files = 0;
        ReadMessages(4000, (ct, param, size, data) => { if (ct == 2 && data.Length > 0) files++; }, quiet: true);
        P($"  Folder {firstDrive}\\: {files} entries came back");
    }

    P("");
    P("Done.");
    return 0;

    // ---------- TightVNC 2.x file transfer (ft-common/FTMessage.h of TightVNC 2.8, GPL) ----------
    // Messages: UINT32 id (0xFC0001xx) + body; strings: UINT32 size + UTF-8 bytes (with a closing 0);
    // paths: "/" = drive list, "/C:/Users/x" (no closing slash). All numbers big-endian.
    void TightFileTransfer()
    {
        P("");
        P("TightVNC file transfer test:");
        W(BE(0xFC000100));                                  // COMPRESSION_SUPPORT_REQUEST
        var (id, body) = TightReply();
        P($"  Compression support: {(id == 0xFC000101 && body.Length > 0 && body[0] == 1 ? "yes" : "no")}");

        ListFolder("/");
        ListFolder("/C:/Users");

        // Download (read only): C:\Windows\win.ini
        var path = "/C:/Windows/win.ini";
        W([.. BE(0xFC00010C), .. Str(path), .. BE64(0)]);   // DOWNLOAD_START_REQUEST
        (id, body) = TightReply();
        if (id != 0xFC00010D) { P($"  Download {path}: refused ({Failure(id, body)})"); }
        else
        {
            var got = new MemoryStream();
            while (true)
            {
                W([.. BE(0xFC00010E), 0, .. BE(32768)]);   // DOWNLOAD_DATA_REQUEST, no compression, 32 KB
                (id, body) = TightReply();
                if (id == 0xFC00010F)
                {
                    uint cs = BE32(body, 1);
                    got.Write(body, 9, (int)cs);
                    continue;
                }
                if (id == 0xFC000110) { P($"  Download {path}: OK, {got.Length} bytes, first line: '{FirstLine(got.ToArray())}'"); break; }
                P($"  Download {path}: failed ({Failure(id, body)})");
                break;
            }
        }

        if (uploadFolder == null) { P("  Upload: not tried (add --upload \"/C:/Users/<name>/Desktop\" to try)"); return; }
        var target = uploadFolder + "/horton-probe.txt";
        var content = Encoding.UTF8.GetBytes($"Horton SSH VNC probe {DateTime.Now:yyyy-MM-dd HH:mm:ss}\r\nIf you can read this, uploading works.\r\n");
        W([.. BE(0xFC000106), .. Str(target), 1, .. BE64(0)]);       // UPLOAD_START_REQUEST, overwrite
        (id, body) = TightReply();
        if (id != 0xFC000107) { P($"  Upload {target}: refused ({Failure(id, body)})"); return; }
        W([.. BE(0xFC000108), 0, .. BE((uint)content.Length), .. BE((uint)content.Length), .. content]); // UPLOAD_DATA_REQUEST
        (id, body) = TightReply();
        if (id != 0xFC000109) { P($"  Upload data: failed ({Failure(id, body)})"); return; }
        var ms = (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        W([.. BE(0xFC00010A), .. BE16(0), .. BE64(ms)]);             // UPLOAD_END_REQUEST
        (id, body) = TightReply();
        P(id == 0xFC00010B ? $"  Upload {target}: OK ({content.Length} bytes)" : $"  Upload end: failed ({Failure(id, body)})");
    }

    void ListFolder(string folder)
    {
        W([.. BE(0xFC000102), 0, .. Str(folder)]);          // FILE_LIST_REQUEST, no compression
        var (id, body) = TightReply();
        if (id != 0xFC000103) { P($"  List {folder}: refused ({Failure(id, body)})"); return; }
        // body: UINT8 level, UINT32 compressed, UINT32 uncompressed, data: UINT32 count, then
        // { UINT64 size, UINT64 modified (ms), UINT16 flags (1 = folder), string name }
        int o = 9;
        uint count = BE32(body, o); o += 4;
        var names = new List<string>();
        for (int i = 0; i < count; i++)
        {
            ulong size = BE64At(body, o); o += 16;
            int flags = body[o] << 8 | body[o + 1]; o += 2;
            int len = (int)BE32(body, o); o += 4;
            var name = Encoding.UTF8.GetString(body, o, len).TrimEnd('\0'); o += len;
            names.Add((flags & 1) != 0 ? name + "/" : $"{name} ({size} B)");
        }
        P($"  List {folder}: {count} entries: " + string.Join("  ", names.Take(25)) + (count > 25 ? "  …" : ""));
    }

    // The next file transfer reply: (message id, body). Other server messages (bell, clipboard) are skipped.
    (uint, byte[]) TightReply()
    {
        while (true)
        {
            byte b = U8();
            if (b == 2) continue;                                       // Bell
            if (b == 3) { Read(3); Read((int)U32()); continue; }        // ServerCutText
            if (b != 0xFC) throw new InvalidDataException($"unexpected server message type {b}");
            var rest = Read(3);
            uint id = 0xFC000000u | (uint)(rest[0] << 16 | rest[1] << 8 | rest[2]);
            switch (id)
            {
                case 0xFC000101: return (id, Read(1));                  // compression support
                case 0xFC000103:                                        // file list
                case 0xFC00010F:                                        // download data
                {
                    var head = Read(9);
                    var data = Read((int)BE32(head, 1));
                    return (id, head.Concat(data).ToArray());
                }
                case 0xFC000110: return (id, Read(9));                  // download end: flags, modified
                case 0xFC000118: return (id, Read(8));                  // folder size
                case 0xFC000119:                                        // last request failed: message
                {
                    var len = U32();
                    return (id, Read((int)len));
                }
                case 0xFC000200: { var len = U32(); Read((int)len); continue; } // UTF-8 clipboard
                default: return (id, Array.Empty<byte>());              // replies without a body
            }
        }
    }

    void VncAuth()
    {
        var challenge = Read(16);
        if (password == null)
        {
            Console.Write("VNC password: ");
            password = ReadSecret();
        }
        var key = new byte[8];
        var pb = Encoding.Latin1.GetBytes(password);
        for (int i = 0; i < 8 && i < pb.Length; i++) key[i] = Reverse(pb[i]);
        using var des = DES.Create();
        des.Key = key;
        W(des.EncryptEcb(challenge, PaddingMode.None));
        P("VNC password sent");
    }

    // Server messages until nothing comes for `ms`. Type 7 = UltraVNC file transfer.
    void ReadMessages(int ms, Action<byte, ushort, uint, byte[]> onFt, bool quiet = false)
    {
        ns.ReadTimeout = ms;
        int count = 0;
        try
        {
            while (true)
            {
                byte t;
                try { t = U8(); }
                catch (IOException e) when (e is not EndOfStreamException) { P(count == 0 ? $"  (no answer in {ms / 1000} s)" : $"  ({count} messages, then quiet)"); return; }
                count++;
                switch (t)
                {
                    case 7:
                        var hd = Read(11);
                        byte ct = hd[0];
                        ushort param = (ushort)(hd[1] | hd[2] << 8); // little-endian, see FT()
                        uint size = BE32(hd, 3), len = BE32(hd, 7);
                        if (len > 10_000_000) { P($"  FileTransfer type {ct}: length {len} is not believable, stop"); return; }
                        var data = Read((int)len);
                        if (!quiet || count <= 3)
                            P($"  FileTransfer content {ct} ({FtName(ct)}), param {param}, size {(int)size}, {len} bytes" +
                              (len > 0 ? ": " + Preview(data) : ""));
                        onFt(ct, param, size, data);
                        break;
                    case 2: P("  Bell"); break;
                    case 3:
                        Read(3);
                        Read((int)U32());
                        P("  ServerCutText (clipboard)");
                        break;
                    case 0:
                        P("  FramebufferUpdate (not asked for), stop reading");
                        return;
                    default:
                        P($"  Unknown message type {t}, stop reading");
                        return;
                }
            }
        }
        catch (EndOfStreamException) { P("  The server CLOSED the connection (it does not know these messages)."); }
        finally { ns.ReadTimeout = 10000; }
    }
}

static string ReadSecret()
{
    var sb = new StringBuilder();
    while (true)
    {
        var k = Console.ReadKey(true);
        if (k.Key == ConsoleKey.Enter) { Console.WriteLine(); return sb.ToString(); }
        if (k.Key == ConsoleKey.Backspace) { if (sb.Length > 0) sb.Length--; continue; }
        sb.Append(k.KeyChar);
    }
}

static byte[] FT(byte contentType, ushort param, uint size, byte[] data)
{
    // UltraVNC quirk: contentParam goes in the sender's own (little-endian) byte order, size and length big-endian.
    var m = new List<byte> { 7, contentType, (byte)param, (byte)(param >> 8) };
    m.AddRange(BE(size));
    m.AddRange(BE((uint)data.Length));
    m.AddRange(data);
    return m.ToArray();
}

static byte Reverse(byte b)
{
    byte r = 0;
    for (int i = 0; i < 8; i++) if ((b & (1 << i)) != 0) r |= (byte)(1 << (7 - i));
    return r;
}

static uint BE32(byte[] b, int o) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);
static byte[] BE(uint v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
static byte[] BE16(ushort v) => new[] { (byte)(v >> 8), (byte)v };
static byte[] BE64(ulong v) => [.. BE((uint)(v >> 32)), .. BE((uint)v)];
static ulong BE64At(byte[] b, int o) => (ulong)BE32(b, o) << 32 | BE32(b, o + 4);
static byte[] Str(string s) { var b = Encoding.UTF8.GetBytes(s + "\0"); return [.. BE((uint)b.Length), .. b]; }
static string Failure(uint id, byte[] body) => id == 0xFC000119
    ? "server says: " + Encoding.UTF8.GetString(body).TrimEnd('\0')
    : $"unexpected reply 0x{id:X8}";
static string FirstLine(byte[] d)
{
    var t = Encoding.Latin1.GetString(d, 0, Math.Min(d.Length, 200));
    var i = t.IndexOfAny(['\r', '\n']);
    return i >= 0 ? t[..i] : t;
}

static string Cap(byte[] c) =>
    $"code 0x{BE32(c, 0):X8}  vendor '{Encoding.ASCII.GetString(c, 4, 4)}'  signature '{Encoding.ASCII.GetString(c, 8, 8)}'";

static string Preview(byte[] d)
{
    var s = new string(Encoding.Latin1.GetString(d, 0, Math.Min(d.Length, 120))
        .Select(ch => ch == '\0' ? '|' : ch < ' ' || ch > '~' ? '.' : ch).ToArray());
    return d.Length > 120 ? s + "…" : s;
}

static string FtName(byte ct) => ct switch
{
    1 => "DirContentRequest", 2 => "DirPacket", 3 => "FileTransferRequest", 4 => "FileHeader", 5 => "FilePacket",
    6 => "EndOfFile", 7 => "AbortFileTransfer", 8 => "FileTransferOffer", 9 => "FileAcceptHeader", 10 => "Command",
    11 => "CommandReturn", 12 => "FileChecksums", 14 => "FileTransferAccess", 15 => "FileTransferProtocolVersion",
    _ => "?"
};

static string TypeName(uint t) => t switch
{
    0 => "0 Invalid", 1 => "1 None", 2 => "2 VNC password", 5 => "5 RA2 (RealVNC)", 6 => "6 RA2ne (RealVNC)",
    16 => "16 Tight", 17 => "17 UltraVNC", 18 => "18 TLS", 19 => "19 VeNCrypt", 20 => "20 SASL",
    30 => "30 Apple ARD", 113 => "113 MS-Logon II", 117 => "117 UltraVNC (MS-Logon)",
    _ => t.ToString()
};
