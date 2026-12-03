using System.IO;
using System.Text.Json;

namespace HortonSSH.Services;

/// <summary>
/// A saved AI conversation, for documenting work ("what did the AI suggest, and what did I do with it").
/// Holds only what really went out (masked) and the answers, with times, the connection's name, the
/// service / model and the buttons used. Always encrypted with a password chosen at saving
/// (PBKDF2-SHA256 + AES-256-GCM, see SecretBox); opened only inside the program, read-only.
/// A changed file fails the GCM check and does not open.
/// </summary>
public sealed class AiLog
{
    public string Session { get; set; } = "";
    public string Service { get; set; } = "";
    public string App { get; set; } = "";
    public DateTime Saved { get; set; }
    public List<AiLogEntry> Entries { get; set; } = new();

    public const string Extension = "hortonai";
    const string Format = "horton-ai-log";

    sealed class FileBody
    {
        public string Format { get; set; } = "";
        public int Version { get; set; }
        public string Salt { get; set; } = "";
        public int Iterations { get; set; }
        public string Data { get; set; } = "";
    }

    static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public void Save(string path, string password)
    {
        var salt = SecretBox.NewSalt();
        var key = SecretBox.DeriveKey(password, salt, SecretBox.DefaultIterations);
        var body = new FileBody
        {
            Format = Format,
            Version = 1,
            Salt = Convert.ToBase64String(salt),
            Iterations = SecretBox.DefaultIterations,
            Data = SecretBox.Encrypt(key, JsonSerializer.Serialize(this, Json))
        };
        Storage.WriteAllTextPrivate(path, JsonSerializer.Serialize(body, new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Is this one of our files? (Before asking the password.)</summary>
    public static bool IsLogFile(string path)
    {
        try { return JsonSerializer.Deserialize<FileBody>(File.ReadAllText(path))?.Format == Format; }
        catch { return false; }
    }

    /// <summary>Null when the password is wrong or the file was changed.</summary>
    public static AiLog? Load(string path, string password)
    {
        var body = JsonSerializer.Deserialize<FileBody>(File.ReadAllText(path));
        if (body == null || body.Format != Format) return null;
        var iterations = Math.Clamp(body.Iterations, 100_000, 5_000_000);
        var key = SecretBox.DeriveKey(password, Convert.FromBase64String(body.Salt), iterations);
        var plain = SecretBox.Decrypt(key, body.Data);
        return plain == null ? null : JsonSerializer.Deserialize<AiLog>(plain, Json);
    }
}

/// <summary>
/// One event. Kind: "question", "answer", "stopped", "error", "insert" (typed into the terminal), "copy".
/// Text: masked, exactly as sent / received (for insert / copy: the command, masked again).
/// </summary>
public sealed class AiLogEntry
{
    public DateTime Time { get; set; }
    public string Kind { get; set; } = "";
    public string Text { get; set; } = "";
}
