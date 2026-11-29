using System.Globalization;
using System.Text;
using Microsoft.Win32;
using HortonSSH.Models;

namespace HortonSSH.Services;

/// <summary>
/// Reads PuTTY saved sessions from HKCU\Software\SimonTatham\PuTTY\Sessions.
/// Only reads – PuTTY's own settings are never modified.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public static class PuttyImporter
{
    const string SessionsKey = @"Software\SimonTatham\PuTTY\Sessions";

    public sealed record Result(List<SessionEntry> Imported, List<string> Skipped);

    public static Result ReadAll()
    {
        var imported = new List<SessionEntry>();
        var skipped = new List<string>();

        using var root = Registry.CurrentUser.OpenSubKey(SessionsKey);
        if (root == null) return new Result(imported, skipped);

        foreach (var raw in root.GetSubKeyNames())
        {
            var name = DecodeName(raw);
            if (name == "Default Settings") continue;

            using var k = root.OpenSubKey(raw);
            if (k == null) continue;

            var protocol = (k.GetValue("Protocol") as string ?? "ssh").ToLowerInvariant();
            if (protocol == "serial")
            {
                var line = (k.GetValue("SerialLine") as string ?? "").Trim().ToUpperInvariant();
                if (line.Length == 0) { skipped.Add($"{name} (serial, no port)"); continue; }
                imported.Add(new SessionEntry
                {
                    Name = name,
                    Group = "PuTTY",
                    Protocol = ConnProtocol.Serial,
                    ComPort = line,
                    BaudRate = k.GetValue("SerialSpeed") is int sp && sp > 0 ? sp : 9600,
                    DataBits = k.GetValue("SerialDataBits") is int db && db is >= 5 and <= 8 ? db : 8,
                    // PuTTY: half stop bits (2 = 1, 3 = 1.5, 4 = 2)
                    StopBits = k.GetValue("SerialStopHalfbits") switch
                    {
                        4 => System.IO.Ports.StopBits.Two,
                        3 => System.IO.Ports.StopBits.OnePointFive,
                        _ => System.IO.Ports.StopBits.One
                    },
                    // PuTTY: 0 none, 1 odd, 2 even, 3 mark, 4 space
                    Parity = k.GetValue("SerialParity") switch
                    {
                        1 => System.IO.Ports.Parity.Odd,
                        2 => System.IO.Ports.Parity.Even,
                        3 => System.IO.Ports.Parity.Mark,
                        4 => System.IO.Ports.Parity.Space,
                        _ => System.IO.Ports.Parity.None
                    },
                    // PuTTY: 0 none, 1 XON/XOFF, 2 RTS/CTS, 3 DSR/DTR (not supported here -> none)
                    Handshake = k.GetValue("SerialFlowControl") switch
                    {
                        1 => System.IO.Ports.Handshake.XOnXOff,
                        2 => System.IO.Ports.Handshake.RequestToSend,
                        _ => System.IO.Ports.Handshake.None
                    },
                });
                continue;
            }
            if (protocol != "ssh")
            {
                skipped.Add($"{name} ({protocol})");
                continue;
            }

            var host = (k.GetValue("HostName") as string ?? "").Trim();
            var user = (k.GetValue("UserName") as string ?? "").Trim();

            // PuTTY allows "user@host" in the host field.
            var at = host.LastIndexOf('@');
            if (at > 0)
            {
                if (user.Length == 0) user = host[..at];
                host = host[(at + 1)..];
            }

            if (host.Length == 0)
            {
                skipped.Add($"{name} (no host)");
                continue;
            }

            int port = 22;
            if (k.GetValue("PortNumber") is int p && p > 0 && p < 65536) port = p;

            var keyFile = (k.GetValue("PublicKeyFile") as string ?? "").Trim();
            var tunnels = ParseTunnels(k.GetValue("PortForwardings") as string);

            imported.Add(new SessionEntry
            {
                Name = name,
                Group = "PuTTY",
                Host = host,
                Port = port,
                User = user,
                Auth = keyFile.Length > 0 ? AuthKind.PrivateKey : AuthKind.Password,
                KeyPath = keyFile.Length > 0 ? keyFile : null,
                Tunnels = tunnels,
                // PuTTY ProxyMethod: 0 none, 1 SOCKS4, 2 SOCKS5, 3 HTTP (telnet/local/ssh proxies are not taken)
                ProxyType = k.GetValue("ProxyMethod") switch
                {
                    1 => ProxyKind.Socks4,
                    2 => ProxyKind.Socks5,
                    3 => ProxyKind.Http,
                    _ => ProxyKind.None
                },
                ProxyHost = (k.GetValue("ProxyHost") as string ?? "").Trim(),
                ProxyPort = k.GetValue("ProxyPort") is int pp && pp is > 0 and < 65536 ? pp : 8080,
                ProxyUser = (k.GetValue("ProxyUsername") as string ?? "").Trim(),
            });
        }

        imported.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        return new Result(imported, skipped);
    }

    /// <summary>
    /// PuTTY "PortForwardings": comma separated, e.g. "L5901=192.168.1.10:5900,4L127.0.0.1:3390=srv:3389,D8080".
    /// Local (L), remote (R) and dynamic/SOCKS (D) forwards are taken.
    /// </summary>
    public static List<TunnelEntry> ParseTunnels(string? value)
    {
        var list = new List<TunnelEntry>();
        if (string.IsNullOrWhiteSpace(value)) return list;
        foreach (var raw in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var e = raw;
            if (e.Length > 0 && (e[0] == '4' || e[0] == '6')) e = e[1..];   // IPv4/IPv6 only flag
            if (e.Length >= 2 && e[0] == 'D')
            {
                // Dynamic (SOCKS): PuTTY saves "D7000=" (empty target after '='); also accept "D7000", "D127.0.0.1:7000="
                var d = e[1..];
                var deq = d.IndexOf('=');
                if (deq >= 0) d = d[..deq];
                var dp = d.Contains(':') ? d[(d.LastIndexOf(':') + 1)..] : d;
                if (int.TryParse(dp, out var port))
                {
                    var dt = new TunnelEntry { Kind = TunnelKind.Dynamic, LocalPort = port, Name = "SOCKS" };
                    if (dt.IsValid) list.Add(dt);
                }
                continue;
            }
            if (e.Length < 2 || (e[0] != 'L' && e[0] != 'R')) continue;
            var kind = e[0] == 'R' ? TunnelKind.Remote : TunnelKind.Local;
            var eq = e.IndexOf('=');
            if (eq < 0) continue;
            var src = e[1..eq];
            var dst = e[(eq + 1)..];

            var lpText = src.Contains(':') ? src[(src.LastIndexOf(':') + 1)..] : src;   // "[addr:]port"
            var c = dst.LastIndexOf(':');
            if (c <= 0) continue;
            var host = dst[..c].Trim('[', ']');
            if (int.TryParse(lpText, out var lp) && int.TryParse(dst[(c + 1)..], out var rp))
            {
                var t = new TunnelEntry { Kind = kind, LocalPort = lp, RemoteHost = host, RemotePort = rp };
                if (t.IsValid) list.Add(t);
            }
        }
        return list;
    }

    /// <summary>
    /// PuTTY escapes session names byte-wise as %XX using the Windows ANSI code page
    /// (e.g. "Kanizsai%20(%E9les%20k%FCls%F5)" = "Kanizsai (éles külső)" with code page 1250).
    /// </summary>
    public static string DecodeName(string raw)
    {
        var bytes = new List<byte>(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] == '%' && i + 2 < raw.Length &&
                byte.TryParse(raw.AsSpan(i + 1, 2), NumberStyles.HexNumber, null, out var b))
            {
                bytes.Add(b);
                i += 2;
            }
            else
            {
                // Non-escaped characters are plain ASCII in practice.
                foreach (var cb in Encoding.UTF8.GetBytes(raw[i].ToString())) bytes.Add(cb);
            }
        }

        var arr = bytes.ToArray();
        // If it happens to be valid UTF-8 with non-ASCII (newer PuTTY builds), use that.
        if (arr.Any(x => x >= 0x80) && IsValidUtf8(arr)) return Encoding.UTF8.GetString(arr);
        return AnsiEncoding().GetString(arr);
    }

    static Encoding AnsiEncoding()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            // The system ANSI code page (what PuTTY itself used), not the user's format culture.
            return Encoding.GetEncoding(GetACP());
        }
        catch
        {
            return Encoding.Latin1;
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern int GetACP();

    static bool IsValidUtf8(byte[] data)
    {
        try { new UTF8Encoding(false, true).GetString(data); return true; }
        catch { return false; }
    }
}
