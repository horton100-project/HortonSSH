using HortonSSH.Models;
using HortonSSH.Views;

namespace HortonSSH.Services;

/// <summary>
/// Trust-on-first-use host key check, same as PuTTY / OpenSSH known_hosts (shared known_hosts.json).
/// A changed key can mean the server was reinstalled – or that someone is intercepting the connection.
/// </summary>
public static class HostKeyVerifier
{
    static readonly object Lock = new();

    /// <summary>Called from the SSH background thread; the question is shown on the UI thread.</summary>
    public static bool Verify(string host, int port, string keyType, string sha256)
    {
        lock (Lock)
        {
            var hp = $"{host.ToLowerInvariant()}:{port}";
            var fp = "SHA256:" + sha256;
            var type = NormalizeType(keyType);
            var same = AppData.KnownHosts.FirstOrDefault(k => k.HostPort == hp && NormalizeType(k.KeyType) == type);
            if (same != null && same.FingerprintSha256 == fp) return true;

            // A key of another type for a known server: also a warning, not the "new server" question.
            // Otherwise a man in the middle could offer an RSA key where an ed25519 one is known and
            // get only the harmless-looking first-connection prompt.
            var other = same == null ? AppData.KnownHosts.FirstOrDefault(k => k.HostPort == hp) : null;
            bool ok = Dialogs.OnUi(() =>
                same != null ? Dialogs.Confirm(Loc.T("HostKey_ChangedTitle"), Loc.T("HostKey_ChangedText", hp, keyType, same.FingerprintSha256, fp), warning: true)
                : other != null ? Dialogs.Confirm(Loc.T("HostKey_ChangedTitle"), Loc.T("HostKey_TypeChangedText", hp, other.KeyType, other.FingerprintSha256, keyType, fp), warning: true)
                : Dialogs.Confirm(Loc.T("HostKey_NewTitle"), Loc.T("HostKey_NewText", hp, keyType, fp)));
            if (!ok) return false;

            Dialogs.OnUi(() =>
            {
                AppData.KnownHosts.RemoveAll(k => k.HostPort == hp && NormalizeType(k.KeyType) == type);
                AppData.KnownHosts.Add(new KnownHost { HostPort = hp, KeyType = keyType, FingerprintSha256 = fp });
                AppData.SaveKnownHosts();
                return Task.FromResult(true);
            });
            return true;
        }
    }

    /// <summary>One RSA key, whatever signature it is used with (ssh-rsa, rsa-sha2-256, rsa-sha2-512).</summary>
    public static string NormalizeType(string keyType) =>
        keyType.StartsWith("rsa-sha2-", StringComparison.Ordinal) ? "ssh-rsa" : keyType;
}
