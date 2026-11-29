using System.Security.Cryptography;
using System.Text;

namespace HortonSSH.Services;

/// <summary>
/// Windows DPAPI wrapper. Encrypted data can only be decrypted by the same Windows user
/// on the same machine (the key comes from the user's Windows logon).
/// </summary>
public static class Secrets
{
    // Extra entropy so other programs using DPAPI for the same user can't trivially reuse our blobs.
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("SshDeck.v1"); // must never change, or saved passwords cannot be read

    /// <summary>Saved passwords are supported on this system (Windows DPAPI; Keychain / libsecret later).</summary>
    public static bool CanSave => OperatingSystem.IsWindows();

    public static string? Protect(string? plain)
    {
        if (string.IsNullOrEmpty(plain)) return null;
        if (!OperatingSystem.IsWindows()) return null; // Keychain / libsecret: later stage
        var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(data);
    }

    public static string? Unprotect(string? blob)
    {
        if (string.IsNullOrEmpty(blob)) return null;
        try
        {
            var data = ProtectedData.Unprotect(Convert.FromBase64String(blob), Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(data);
        }
        catch
        {
            return null; // e.g. file copied from another user/PC
        }
    }
}
