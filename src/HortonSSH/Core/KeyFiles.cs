using System.IO;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace HortonSSH.Services;

/// <summary>Checks private key files, so a wrong or broken file is found right away (not at the next login).</summary>
public static class KeyFiles
{
    public enum Kind { Ok, NeedsPassphrase, Missing, Invalid }

    /// <summary>~/ and %VARS% expanded; a .pub file is replaced by its private pair next to it.</summary>
    public static string Normalize(string path)
    {
        path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        if (path.StartsWith("~/") || path.StartsWith("~\\"))
            path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path[2..]);
        if (path.EndsWith(".pub", StringComparison.OrdinalIgnoreCase) && File.Exists(path[..^4]))
            path = path[..^4]; // the public half was chosen: use the private key beside it
        return path;
    }

    /// <summary>Tries to read the key without a passphrase. Error: why it is not a usable private key.</summary>
    public static (Kind Kind, string? Error) Check(string path)
    {
        if (!File.Exists(path)) return (Kind.Missing, null);
        try
        {
            using var _ = new PrivateKeyFile(path);
            return (Kind.Ok, null);
        }
        catch (SshPassPhraseNullOrEmptyException) { return (Kind.NeedsPassphrase, null); }
        catch (Exception ex) { return (Kind.Invalid, ex.Message); }
    }

    /// <summary>True if the passphrase opens the key.</summary>
    public static PrivateKeyFile? TryOpen(string path, string passphrase)
    {
        try { return new PrivateKeyFile(path, passphrase); }
        catch { return null; }
    }
}
