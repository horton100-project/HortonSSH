using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using SshDeck.Models;

namespace HortonSSH;

/// <summary>
/// Data files, same format as the Windows (WPF) version.
/// Windows: %APPDATA%\HortonSSH, Linux and macOS: ~/.config/HortonSSH.
/// </summary>
public static class Store
{
    public static string DataDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HortonSSH");

    static readonly JsonSerializerOptions Opts = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    public static List<T> LoadList<T>(string file)
    {
        try
        {
            var p = Path.Combine(DataDir, file);
            if (!File.Exists(p)) return new();
            return JsonSerializer.Deserialize<List<T>>(File.ReadAllText(p, Encoding.UTF8), Opts) ?? new();
        }
        catch { return new(); }
    }

    public static void SaveList<T>(string file, List<T> data)
    {
        Directory.CreateDirectory(DataDir);
        var p = Path.Combine(DataDir, file);
        var tmp = p + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(data, Opts), new UTF8Encoding(false));
        File.Move(tmp, p, overwrite: true);
    }

    static readonly object HostKeyLock = new();

    /// <summary>Trust on first use, like OpenSSH known_hosts. ask(title, text) shows the question (any thread).</summary>
    public static bool VerifyHostKey(string host, int port, string keyType, string sha256, Func<string, string, bool> ask)
    {
        lock (HostKeyLock)
        {
            var list = LoadList<KnownHost>("known_hosts.json");
            var hp = $"{host.ToLowerInvariant()}:{port}";
            var fp = "SHA256:" + sha256;
            var same = list.FirstOrDefault(k => k.HostPort == hp && k.KeyType == keyType);
            if (same != null && same.FingerprintSha256 == fp) return true;

            bool ok = same == null
                ? ask("Új szerver",
                    $"Most csatlakozol először ehhez a szerverhez:\n{hp}\n\nKulcs: {keyType}\n{fp}\n\nMegbízol benne?")
                : ask("FIGYELEM: megváltozott a szerver kulcsa!",
                    $"{hp}\n\nA mentett kulcs:\n{same.FingerprintSha256}\n\nA mostani kulcs:\n{fp}\n\n" +
                    "Ha a szervert nem telepítették újra, valaki lehallgathatja a kapcsolatot. Folytatod?");
            if (!ok) return false;

            list.RemoveAll(k => k.HostPort == hp && k.KeyType == keyType);
            list.Add(new KnownHost { HostPort = hp, KeyType = keyType, FingerprintSha256 = fp });
            SaveList("known_hosts.json", list);
            return true;
        }
    }
}
