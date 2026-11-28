using System.Windows;
using SshDeck.Models;

namespace SshDeck.Services;

/// <summary>
/// Trust-on-first-use host key check, same idea as PuTTY / OpenSSH known_hosts.
/// A changed key can mean the server was reinstalled – or that someone is intercepting the connection.
/// </summary>
public static class HostKeyVerifier
{
    static readonly object Lock = new();

    /// <summary>Called from the SSH background thread. Shows dialogs on the UI thread.</summary>
    public static bool Verify(string host, int port, string keyType, string sha256)
    {
        lock (Lock)
        {
            var hp = $"{host.ToLowerInvariant()}:{port}";
            var fp = "SHA256:" + sha256;

            var sameType = AppData.KnownHosts.FirstOrDefault(k => k.HostPort == hp && k.KeyType == keyType);
            if (sameType != null && sameType.FingerprintSha256 == fp) return true;

            bool changed = sameType != null;
            bool accepted = Application.Current.Dispatcher.Invoke(() =>
            {
                var owner = Application.Current.MainWindow;
                if (changed)
                {
                    var msg = Loc.T("HostKey_ChangedText", hp, keyType, sameType!.FingerprintSha256, fp);
                    return MessageBox.Show(owner, msg, Loc.T("HostKey_ChangedTitle"),
                        MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
                }
                else
                {
                    var msg = Loc.T("HostKey_NewText", hp, keyType, fp);
                    return MessageBox.Show(owner, msg, Loc.T("HostKey_NewTitle"),
                        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes;
                }
            });

            if (!accepted) return false;

            Application.Current.Dispatcher.Invoke(() =>
            {
                AppData.KnownHosts.RemoveAll(k => k.HostPort == hp && k.KeyType == keyType);
                AppData.KnownHosts.Add(new KnownHost { HostPort = hp, KeyType = keyType, FingerprintSha256 = fp });
                AppData.SaveKnownHosts();
            });
            return true;
        }
    }
}
