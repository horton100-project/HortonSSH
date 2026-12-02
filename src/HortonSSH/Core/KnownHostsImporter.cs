using System.Security.Cryptography;
using HortonSSH.Models;

namespace HortonSSH.Services;

/// <summary>
/// Takes the host keys from an OpenSSH known_hosts file, so servers the user already trusts with the
/// ssh command are not "new" here (and a changed key gives a warning, not a first-connection prompt).
/// Keys already known here are never overwritten.
/// </summary>
public static class KnownHostsImporter
{
    /// <param name="Added">keys taken over</param>
    /// <param name="Same">already known with the same key</param>
    /// <param name="Different">known here with ANOTHER key: kept, the next connection decides (warning)</param>
    /// <param name="Hashed">hashed host names (HashKnownHosts): cannot be read back</param>
    /// <param name="Skipped">patterns, @cert-authority / @revoked lines, broken lines</param>
    public sealed record Result(int Added, int Same, int Different, int Hashed, int Skipped);

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "known_hosts");

    /// <summary>Reads the file and adds the new keys to AppData.KnownHosts (saved if anything was added).</summary>
    public static Result Import(string path)
    {
        int added = 0, same = 0, different = 0, hashed = 0, skipped = 0;
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            if (line[0] == '@') { skipped++; continue; } // @cert-authority, @revoked
            var parts = line.Split((char[]?)null, 4, StringSplitOptions.RemoveEmptyEntries); // hosts type key [comment]
            if (parts.Length < 3) { skipped++; continue; }
            if (parts[0].StartsWith("|1|", StringComparison.Ordinal)) { hashed++; continue; }

            byte[] blob;
            try { blob = Convert.FromBase64String(parts[2]); }
            catch { skipped++; continue; }
            var fp = "SHA256:" + Convert.ToBase64String(SHA256.HashData(blob)).TrimEnd('=');
            var type = parts[1];
            var normType = HostKeyVerifier.NormalizeType(type);

            foreach (var h in parts[0].Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (h.Contains('*') || h.Contains('?') || h.StartsWith('!')) { skipped++; continue; }
                string host;
                int port = 22;
                if (h.StartsWith('['))
                {
                    var end = h.IndexOf("]:", StringComparison.Ordinal);
                    if (end < 0 || !int.TryParse(h[(end + 2)..], out port) || port is < 1 or > 65535) { skipped++; continue; }
                    host = h[1..end];
                }
                else host = h;

                var hp = $"{host.ToLowerInvariant()}:{port}";
                var existing = AppData.KnownHosts.FirstOrDefault(k => k.HostPort == hp && HostKeyVerifier.NormalizeType(k.KeyType) == normType);
                if (existing != null)
                {
                    if (existing.FingerprintSha256 == fp) same++; else different++;
                    continue;
                }
                AppData.KnownHosts.Add(new KnownHost { HostPort = hp, KeyType = type, FingerprintSha256 = fp });
                added++;
            }
        }
        if (added > 0) AppData.SaveKnownHosts();
        return new Result(added, same, different, hashed, skipped);
    }
}
