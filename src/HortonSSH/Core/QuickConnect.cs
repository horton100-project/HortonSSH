using HortonSSH.Models;

namespace HortonSSH.Services;

/// <summary>
/// Parses a quick-connect address into a temporary (unsaved) session.
/// Accepts: host · user@host · host:2222 · user@host:2222 · [fe80::1]:22 ·
/// and a pasted command line: ssh user@host -p 2222 -l user -i C:\key.ppk
/// </summary>
public static class QuickConnect
{
    public static SessionEntry? Parse(string input)
    {
        var t = input.Trim();
        if (t.StartsWith("ssh ", StringComparison.OrdinalIgnoreCase)) t = t[4..].Trim();

        string? user = null, target = null, key = null;
        int? port = null;
        var parts = SplitArgs(t);
        for (int i = 0; i < parts.Count; i++)
        {
            var a = parts[i];
            if (a == "-p" && i + 1 < parts.Count) { if (int.TryParse(parts[++i], out var p)) port = p; else return null; }
            else if (a == "-l" && i + 1 < parts.Count) user = parts[++i];
            else if (a == "-i" && i + 1 < parts.Count) key = parts[++i];
            else if (a.StartsWith('-')) { /* other ssh options are ignored */ }
            else if (target == null) target = a;
        }
        if (string.IsNullOrWhiteSpace(target)) return null;

        var at = target.LastIndexOf('@');
        if (at > 0) { user ??= target[..at]; target = target[(at + 1)..]; }

        string host;
        if (target.StartsWith('['))                      // [IPv6]:port
        {
            var end = target.IndexOf(']');
            if (end < 0) return null;
            host = target[1..end];
            var rest = target[(end + 1)..];
            if (rest.StartsWith(':') && int.TryParse(rest[1..], out var p6)) port ??= p6;
        }
        else if (target.Count(c => c == ':') == 1)        // host:port
        {
            var c = target.IndexOf(':');
            host = target[..c];
            if (int.TryParse(target[(c + 1)..], out var p)) port ??= p; else return null;
        }
        else host = target;                               // host, or a bare IPv6 address

        host = host.Trim();
        var finalPort = port ?? 22;
        if (host.Length == 0 || finalPort is < 1 or > 65535) return null;

        var display = $"{(string.IsNullOrEmpty(user) ? "" : user + "@")}{host}{(finalPort != 22 ? ":" + finalPort : "")}";
        return new SessionEntry
        {
            Name = display,
            Host = host,
            Port = finalPort,
            User = user?.Trim() ?? "",
            Auth = key != null ? AuthKind.PrivateKey : AuthKind.Password,
            KeyPath = key
        };
    }

    /// <summary>Splits on spaces, keeping "quoted parts" together (for key paths with spaces).</summary>
    static List<string> SplitArgs(string s)
    {
        var list = new List<string>();
        var cur = new System.Text.StringBuilder();
        bool quoted = false;
        foreach (var ch in s)
        {
            if (ch == '"') { quoted = !quoted; continue; }
            if (ch == ' ' && !quoted) { if (cur.Length > 0) { list.Add(cur.ToString()); cur.Clear(); } continue; }
            cur.Append(ch);
        }
        if (cur.Length > 0) list.Add(cur.ToString());
        return list;
    }
}
