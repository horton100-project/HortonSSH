using System.IO;
using HortonSSH.Models;

namespace HortonSSH.Services;

/// <summary>
/// Reads the OpenSSH client configuration (~/.ssh/config) into sessions:
/// Host, HostName, User, Port, IdentityFile, ProxyJump, LocalForward, DynamicForward, RemoteForward.
/// Host patterns with wildcards (*, ?, !) are not sessions; "Host *" values are used as defaults.
/// </summary>
public static class SshConfigImporter
{
    public sealed class Result
    {
        public List<SessionEntry> Imported { get; } = new();
        public List<string> Skipped { get; } = new();
    }

    public const string GroupName = "ssh config";

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "config");

    sealed class Block
    {
        public List<string> Patterns { get; } = new();
        public List<(string Key, string Value)> Options { get; } = new();
    }

    public static Result Read(string path)
    {
        var blocks = new List<Block>();
        var current = new Block { Patterns = { "*" } }; // options before the first Host line apply to all
        blocks.Add(current);

        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var (key, value) = Split(line);
            if (key.Length == 0) continue;
            if (key.Equals("Host", StringComparison.OrdinalIgnoreCase))
            {
                current = new Block();
                current.Patterns.AddRange(Words(value));
                blocks.Add(current);
            }
            else if (key.Equals("Match", StringComparison.OrdinalIgnoreCase))
            {
                current = new Block(); // Match blocks are not supported: their options are ignored
                blocks.Add(current);
            }
            else current.Options.Add((key, value));
        }

        var result = new Result();
        var aliases = blocks.SelectMany(b => b.Patterns).Where(p => !IsPattern(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var p in blocks.SelectMany(b => b.Patterns).Where(p => IsPattern(p) && p != "*").Distinct())
            result.Skipped.Add(p);

        var byAlias = new Dictionary<string, SessionEntry>(StringComparer.OrdinalIgnoreCase);
        var jumps = new List<(SessionEntry Session, string Jump)>();
        foreach (var alias in aliases)
        {
            // OpenSSH: the first value found for an option wins, blocks in file order.
            var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var forwards = new List<(string Key, string Value)>();
            foreach (var b in blocks.Where(b => b.Patterns.Any(p => Matches(p, alias)) && !b.Patterns.Any(p => p.StartsWith('!') && Matches(p[1..], alias))))
                foreach (var (k, v) in b.Options)
                {
                    if (k.EndsWith("Forward", StringComparison.OrdinalIgnoreCase)) forwards.Add((k, v));
                    else opts.TryAdd(k, v);
                }

            var s = new SessionEntry
            {
                Name = alias,
                Group = GroupName,
                Host = opts.GetValueOrDefault("HostName", alias).Replace("%h", alias),
                User = opts.GetValueOrDefault("User", ""),
                Port = int.TryParse(opts.GetValueOrDefault("Port"), out var port) && port is > 0 and <= 65535 ? port : 22
            };
            if (opts.TryGetValue("IdentityFile", out var key))
            {
                s.Auth = AuthKind.PrivateKey;
                s.KeyPath = ExpandHome(key.Trim('"'));
            }
            foreach (var (k, v) in forwards)
                if (ParseForward(k, v) is { } t) s.Tunnels.Add(t);
            if (opts.TryGetValue("ProxyJump", out var pj) && !pj.Equals("none", StringComparison.OrdinalIgnoreCase))
                jumps.Add((s, pj.Split(',')[^1].Trim())); // the hop next to the target

            byAlias[alias] = s;
            result.Imported.Add(s);
        }

        // ProxyJump: another Host of the file, or user@host:port (a new session is made for it).
        foreach (var (s, jump) in jumps)
        {
            if (byAlias.TryGetValue(jump, out var j)) { s.JumpSessionId = j.Id; continue; }
            var q = QuickConnect.Parse(jump);
            if (q == null) continue;
            var existing = result.Imported.FirstOrDefault(x => x.Host.Equals(q.Host, StringComparison.OrdinalIgnoreCase) && x.Port == q.Port);
            if (existing == null)
            {
                q.Group = GroupName;
                result.Imported.Add(q);
                existing = q;
            }
            s.JumpSessionId = existing.Id;
        }
        return result;
    }

    static (string Key, string Value) Split(string line)
    {
        int i = line.IndexOfAny(new[] { ' ', '\t', '=' });
        if (i < 0) return (line, "");
        var key = line[..i];
        var value = line[(i + 1)..].TrimStart(' ', '\t', '=').Trim();
        return (key, value);
    }

    static IEnumerable<string> Words(string s) => s.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).Select(w => w.Trim('"'));

    static bool IsPattern(string p) => p.IndexOfAny(new[] { '*', '?', '!' }) >= 0;

    static bool Matches(string pattern, string alias)
    {
        if (pattern.StartsWith('!')) return false;
        var rx = "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$";
        return System.Text.RegularExpressions.Regex.IsMatch(alias, rx, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    static string ExpandHome(string p) =>
        p.StartsWith("~/") || p.StartsWith("~\\")
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), p[2..])
            : p;

    /// <summary>"LocalForward [bind:]8080 host:80", "DynamicForward 1080", "RemoteForward 9000 localhost:3000".</summary>
    static TunnelEntry? ParseForward(string key, string value)
    {
        var w = Words(value).ToList();
        if (w.Count == 0) return null;
        static int Port(string s) => int.TryParse(s.Split(':')[^1], out var p) ? p : 0;
        if (key.Equals("DynamicForward", StringComparison.OrdinalIgnoreCase))
            return Port(w[0]) is var dp and > 0 ? new TunnelEntry { Kind = TunnelKind.Dynamic, LocalPort = dp } : null;
        if (w.Count < 2) return null;
        var target = w[1];
        int colon = target.LastIndexOf(':');
        if (colon <= 0) return null;
        var t = new TunnelEntry
        {
            Kind = key.Equals("RemoteForward", StringComparison.OrdinalIgnoreCase) ? TunnelKind.Remote : TunnelKind.Local,
            LocalPort = Port(w[0]),
            RemoteHost = target[..colon].Trim('[', ']'),
            RemotePort = int.TryParse(target[(colon + 1)..], out var rp) ? rp : 0
        };
        return t.IsValid ? t : null;
    }
}
