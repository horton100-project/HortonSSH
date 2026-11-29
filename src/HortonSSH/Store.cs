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
            var same = AppData.KnownHosts.FirstOrDefault(k => k.HostPort == hp && k.KeyType == keyType);
            if (same != null && same.FingerprintSha256 == fp) return true;

            bool changed = same != null;
            bool ok = Dialogs.OnUi(() => changed
                ? Dialogs.Confirm(Loc.T("HostKey_ChangedTitle"), Loc.T("HostKey_ChangedText", hp, keyType, same!.FingerprintSha256, fp), warning: true)
                : Dialogs.Confirm(Loc.T("HostKey_NewTitle"), Loc.T("HostKey_NewText", hp, keyType, fp)));
            if (!ok) return false;

            Dialogs.OnUi(() =>
            {
                AppData.KnownHosts.RemoveAll(k => k.HostPort == hp && k.KeyType == keyType);
                AppData.KnownHosts.Add(new KnownHost { HostPort = hp, KeyType = keyType, FingerprintSha256 = fp });
                AppData.SaveKnownHosts();
                return Task.FromResult(true);
            });
            return true;
        }
    }
}
