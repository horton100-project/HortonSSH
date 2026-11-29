using System.Security.Cryptography;
using System.Text;

namespace HortonSSH.Services;

/// <summary>
/// Password-based encryption for moving saved passwords to another PC (export file).
/// Key: PBKDF2-HMAC-SHA256 (random 16-byte salt, many iterations). Cipher: AES-256-GCM (random 12-byte nonce, 16-byte tag).
/// Format of one value: base64(nonce | ciphertext | tag).
/// </summary>
public static class SecretBox
{
    public const int DefaultIterations = 600_000;
    public const string CheckText = "SshDeck"; // must stay: it checks passwords of files made with any version

    public static byte[] NewSalt() => RandomNumberGenerator.GetBytes(16);

    public static byte[] DeriveKey(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, 32);

    public static string Encrypt(byte[] key, string plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var pt = Encoding.UTF8.GetBytes(plain);
        var ct = new byte[pt.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(key, 16))
            aes.Encrypt(nonce, pt, ct, tag);
        var all = new byte[nonce.Length + ct.Length + tag.Length];
        nonce.CopyTo(all, 0);
        ct.CopyTo(all, nonce.Length);
        tag.CopyTo(all, nonce.Length + ct.Length);
        CryptographicOperations.ZeroMemory(pt);
        return Convert.ToBase64String(all);
    }

    /// <summary>Null if the key is wrong or the data was changed (GCM tag check fails).</summary>
    public static string? Decrypt(byte[] key, string? b64)
    {
        if (string.IsNullOrEmpty(b64)) return null;
        try
        {
            var all = Convert.FromBase64String(b64);
            if (all.Length < 12 + 16) return null;
            var nonce = all[..12];
            var tag = all[^16..];
            var ct = all[12..^16];
            var pt = new byte[ct.Length];
            using (var aes = new AesGcm(key, 16))
                aes.Decrypt(nonce, ct, tag, pt);
            var s = Encoding.UTF8.GetString(pt);
            CryptographicOperations.ZeroMemory(pt);
            return s;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
    }
}
