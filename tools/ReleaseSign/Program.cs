using System.Security.Cryptography;
using System.Text;
using HortonSSH.Services;

// Horton SSH release signing (maintainer only).
//   dotnet run --project tools/ReleaseSign -- keygen            once: new key pair (asks a password)
//   dotnet run --project tools/ReleaseSign -- sign 0.3.2 FILES  writes FILE.sig next to each file
//   dotnet run --project tools/ReleaseSign -- verify 0.3.2 FILES checks FILE.sig with the built-in public key
// The private key: %USERPROFILE%\.horton-release\release-key.pem (encrypted with the password).
// Keep it and the password safe, and a backup of both somewhere else: without them no update can be signed.

var keyDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".horton-release");
var keyFile = Path.Combine(keyDir, "release-key.pem");
var repoRoot = FindRepoRoot();
var publicKeyFile = Path.Combine(repoRoot, "src", "HortonSSH", "Core", "ReleaseKey.cs");

if (args.Length == 0) { Usage(); return 1; }
switch (args[0])
{
    case "keygen": return KeyGen(args.Contains("--force"));
    case "sign" when args.Length >= 3: return Sign(args[1], args[2..]);
    case "verify" when args.Length >= 3: return Verify(args[1], args[2..]);
    default: Usage(); return 1;
}

int KeyGen(bool force)
{
    if (File.Exists(keyFile) && !force)
    {
        Console.WriteLine($"There is already a key: {keyFile}\nA new key would make every installed copy reject your updates.\nUse --force only if you really mean it.");
        return 1;
    }
    var pw = AskPassword("New key password (at least 12 characters): ");
    if (pw.Length < 12) { Console.WriteLine($"Too short ({pw.Length} characters, at least 12 are needed)."); return 1; }
    if (AskPassword("Again: ") != pw) { Console.WriteLine("The two passwords differ."); return 1; }

    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var pbe = new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 600_000);
    Directory.CreateDirectory(keyDir);
    File.WriteAllText(keyFile, key.ExportEncryptedPkcs8PrivateKeyPem(pw, pbe));
    if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(keyFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);

    var pub = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
    File.WriteAllText(publicKeyFile,
        "namespace HortonSSH.Services;\r\n\r\n" +
        "/// <summary>Public key of the release signing key (tools/ReleaseSign keygen). Updates must be signed with its pair.</summary>\r\n" +
        "public static class ReleaseKey\r\n{\r\n" +
        $"    public const string PublicKey = \"{pub}\";\r\n" +
        "}\r\n", new UTF8Encoding(false));

    Console.WriteLine($"Private key: {keyFile}");
    Console.WriteLine($"Public key written to: {publicKeyFile}");
    Console.WriteLine($"Fingerprint: {ReleaseSignature.Fingerprint(pub)}");
    Console.WriteLine("Back up the key file and remember the password!");
    return 0;
}

int Sign(string version, string[] files)
{
    if (!File.Exists(keyFile)) { Console.WriteLine($"No key: {keyFile} (run keygen first)."); return 1; }
    using var key = ECDsa.Create();
    try { key.ImportFromEncryptedPem(File.ReadAllText(keyFile), AskPassword("Key password: ")); }
    catch (CryptographicException) { Console.WriteLine("Wrong password."); return 1; }

    // Only sign with the key whose public half is built into the program.
    var pub = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
    if (pub != ReadBuiltInKey()) { Console.WriteLine("This key is not the one built into the program (ReleaseKey.cs)."); return 1; }

    foreach (var f in Expand(files))
    {
        string sha;
        using (var s = File.OpenRead(f)) sha = ReleaseSignature.Sha256Hex(s);
        File.WriteAllText(f + ReleaseSignature.Extension, ReleaseSignature.Sign(key, Path.GetFileName(f), version, sha) + "\n");
        Console.WriteLine($"signed: {Path.GetFileName(f)}");
    }
    return 0;
}

int Verify(string version, string[] files)
{
    var pub = ReadBuiltInKey();
    int bad = 0;
    foreach (var f in Expand(files))
    {
        var sigFile = f + ReleaseSignature.Extension;
        string sha;
        using (var s = File.OpenRead(f)) sha = ReleaseSignature.Sha256Hex(s);
        bool ok = File.Exists(sigFile) && ReleaseSignature.Verify(pub, File.ReadAllText(sigFile), Path.GetFileName(f), version, sha);
        Console.WriteLine($"{(ok ? "OK  " : "BAD ")} {Path.GetFileName(f)}");
        if (!ok) bad++;
    }
    return bad == 0 ? 0 : 2;
}

string ReadBuiltInKey()
{
    var text = File.ReadAllText(publicKeyFile);
    var i = text.IndexOf("PublicKey = \"", StringComparison.Ordinal) + "PublicKey = \"".Length;
    return text[i..text.IndexOf('"', i)];
}

// Release files only: not the .sha256 / .sig files themselves.
static IEnumerable<string> Expand(string[] patterns) => patterns
    .SelectMany(p => p.Contains('*') ? Directory.GetFiles(Path.GetDirectoryName(Path.GetFullPath(p))!, Path.GetFileName(p)) : new[] { p })
    .Where(f => !f.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase) && !f.EndsWith(ReleaseSignature.Extension, StringComparison.OrdinalIgnoreCase))
    .Distinct();

static string AskPassword(string prompt)
{
    Console.Write(prompt);
    var sb = new StringBuilder();
    while (true)
    {
        var k = Console.ReadKey(intercept: true);
        if (k.Key == ConsoleKey.Enter) break;
        if (k.Key == ConsoleKey.Backspace)
        {
            if (sb.Length > 0) { sb.Length--; Console.Write("\b \b"); }
            continue;
        }
        if (!char.IsControl(k.KeyChar)) { sb.Append(k.KeyChar); Console.Write('*'); }
    }
    Console.WriteLine();
    return sb.ToString();
}

static string FindRepoRoot()
{
    var d = new DirectoryInfo(AppContext.BaseDirectory);
    while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "HortonSSH"))) d = d.Parent;
    return d?.FullName ?? Directory.GetCurrentDirectory();
}

static void Usage() => Console.WriteLine("usage: keygen [--force] | sign <version> <files> | verify <version> <files>");
