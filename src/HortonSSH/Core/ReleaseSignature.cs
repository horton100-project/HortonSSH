using System.Security.Cryptography;
using System.Text;

namespace HortonSSH.Services;

/// <summary>
/// Release signatures (ECDSA P-256, SHA-256). What is signed is not only the file's hash but also its name
/// and the release version, so an older (validly signed) file cannot be passed off as a newer release.
/// The private key stays on the maintainer's computer (tools/ReleaseSign); the public key is built in.
/// Shared by the program (Updater) and the signing tool.
/// </summary>
public static class ReleaseSignature
{
    public const string Extension = ".sig";

    /// <summary>The signed text: format tag, file name, version, SHA-256 of the file (hex, lower case).</summary>
    public static byte[] Message(string fileName, string version, string sha256Hex) =>
        Encoding.UTF8.GetBytes($"horton-ssh-release-v1\n{fileName}\n{version}\n{sha256Hex.ToLowerInvariant()}\n");

    public static string Sha256Hex(Stream s) => Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();

    /// <summary>The .sig file's content: the signature in Base64 (IEEE P1363, 64 bytes).</summary>
    public static string Sign(ECDsa key, string fileName, string version, string sha256Hex) =>
        Convert.ToBase64String(key.SignData(Message(fileName, version, sha256Hex), HashAlgorithmName.SHA256));

    /// <summary>True only for a valid signature by the given public key (Base64 SubjectPublicKeyInfo).</summary>
    public static bool Verify(string publicKeyBase64, string sigText, string fileName, string version, string sha256Hex)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64), out _);
            var sig = Convert.FromBase64String(sigText.Trim());
            return key.VerifyData(Message(fileName, version, sha256Hex), sig, HashAlgorithmName.SHA256);
        }
        catch { return false; }
    }

    /// <summary>Short fingerprint of a public key, to compare by eye (SHA-256 of the key, first 16 hex).</summary>
    public static string Fingerprint(string publicKeyBase64) =>
        Convert.ToHexString(SHA256.HashData(Convert.FromBase64String(publicKeyBase64)))[..16].ToLowerInvariant();
}
