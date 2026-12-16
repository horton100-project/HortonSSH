using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HortonSSH.Models;

namespace HortonSSH.Services;

/// <summary>
/// Stores everything as readable JSON files in the data folder: %APPDATA%\HortonSSH by default (before the
/// rename: %APPDATA%\SshDeck), a "HortonSSH-data" folder next to the program (portable), or a folder the
/// user chose (Tools > Data folder location; the choice is kept in data-location.txt in the default folder).
/// Passwords are not in these files: they are in the system password store.
/// </summary>
public static class Storage
{
    /// <summary>A data file could not be read (it is kept, defaults are used). The UI shows it.</summary>
    public static event Action<string>? LoadFailed;
    /// <summary>A data file was saved (file name). Used by the automatic backup.</summary>
    public static event Action<string>? Saved;

    /// <summary>The usual data folder (Windows %APPDATA%\HortonSSH, Linux ~/.config/HortonSSH).</summary>
    public static string DefaultDataDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppInfo.FolderName);

    /// <summary>Portable use (e.g. on a USB stick): if this folder exists next to the program, it is the data folder.</summary>
    public static string PortableDataDir => Path.Combine(AppContext.BaseDirectory, "HortonSSH-data");

    /// <summary>In the default folder: the path of the data folder the user chose (absent = the default).</summary>
    public static string LocationFile => Path.Combine(DefaultDataDir, "data-location.txt");

    /// <summary>
    /// In the default folder: a move chosen in the menu, done at the next start before anything is loaded
    /// (line 1: the new folder, line 2: "copy" = copy the current data there, "use" = use the data already there).
    /// </summary>
    public static string MoveFile => Path.Combine(DefaultDataDir, "data-move.txt");

    public static bool IsPortable { get; private set; }
    /// <summary>The chosen data folder could not be reached at start (its path); the default one is used now.</summary>
    public static string? DataDirMissing { get; private set; }
    /// <summary>The data was moved at this start (new folder), or the move failed (error text).</summary>
    public static string? MovedTo { get; private set; }
    public static string? MoveError { get; private set; }

    public static string DataDir { get; } = ResolveDataDir();

    static string ResolveDataDir()
    {
        try
        {
            if (Directory.Exists(PortableDataDir)) { IsPortable = true; return PortableDataDir; }
        }
        catch { }

        string current = DefaultDataDir;
        try
        {
            if (File.Exists(LocationFile))
            {
                var p = File.ReadAllText(LocationFile).Trim();
                if (p.Length > 0)
                {
                    if (Directory.Exists(p)) current = p;
                    else DataDirMissing = p; // e.g. a network drive not connected: the default is used, the user is told
                }
            }
        }
        catch { }

        // A move chosen last time: the program was closed since, so the data is complete and nothing is open.
        try
        {
            if (File.Exists(MoveFile) && DataDirMissing == null)
            {
                var lines = File.ReadAllLines(MoveFile);
                File.Delete(MoveFile);
                var target = lines.Length > 0 ? lines[0].Trim() : "";
                bool copy = lines.Length < 2 || lines[1].Trim() != "use";
                if (target.Length > 0 && !SamePath(target, current))
                {
                    Directory.CreateDirectory(target);
                    if (copy) CopyData(current, target);
                    if (SamePath(target, DefaultDataDir)) File.Delete(LocationFile);
                    else
                    {
                        Directory.CreateDirectory(DefaultDataDir);
                        File.WriteAllText(LocationFile, target);
                    }
                    MovedTo = target;
                    return target;
                }
            }
        }
        catch (Exception ex) { MoveError = ex.Message; }
        return current;
    }

    public static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                      Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                      OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    /// <summary>True when one folder is inside the other (a copy would run into itself).</summary>
    public static bool Nested(string a, string b)
    {
        var cmp = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        string A = Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string B = Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return A.StartsWith(B, cmp) || B.StartsWith(A, cmp);
    }

    /// <summary>Copies the data folder (with backups), not the location / move notes. Existing files are replaced.</summary>
    static void CopyData(string from, string to)
    {
        if (!Directory.Exists(from)) return;
        foreach (var dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(file);
            if (name is "data-location.txt" or "data-move.txt" || name.EndsWith(".tmp")) continue;
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)), overwrite: true);
        }
    }

    /// <summary>
    /// Tools > Data folder location: the data goes to <paramref name="target"/> at the next start
    /// (copy = take the current data along; otherwise use the data already there).
    /// </summary>
    public static void ScheduleMove(string target, bool copy)
    {
        Directory.CreateDirectory(DefaultDataDir);
        File.WriteAllLines(MoveFile, new[] { target, copy ? "copy" : "use" });
    }

    /// <summary>Has Horton SSH data in it (sessions or settings).</summary>
    public static bool HasData(string dir) =>
        File.Exists(Path.Combine(dir, "sessions.json")) || File.Exists(Path.Combine(dir, "settings.json"));

    static readonly JsonSerializerOptions Opts = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // keep á, é, ő readable
        Converters = { new JsonStringEnumConverter() }
    };

    static string PathOf(string name) => Path.Combine(DataDir, name);

    // ---------- Linux / macOS: the data is the user's alone (0600 files, 0700 folders) ----------
    // (On Windows the per-user profile folders already keep other users out.)

    const UnixFileMode FileMode600 = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    const UnixFileMode DirMode700 = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>Only the owner may read or write the file (Linux / macOS; nothing on Windows).</summary>
    public static void PrivateFile(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        try { File.SetUnixFileMode(path, FileMode600); } catch { }
    }

    /// <summary>
    /// Opens a file for writing that is private from the first moment (Linux / macOS: created 0600, not
    /// first with the default rights and tightened afterwards).
    /// </summary>
    public static FileStream CreatePrivate(string path, FileMode mode = FileMode.Create)
    {
        if (OperatingSystem.IsWindows()) return new FileStream(path, mode, FileAccess.Write, FileShare.Read);
        var fs = new FileStream(path, new FileStreamOptions { Mode = mode, Access = FileAccess.Write, Share = FileShare.Read, UnixCreateMode = FileMode600 });
        try { File.SetUnixFileMode(path, FileMode600); } catch { } // an existing file keeps its old rights otherwise
        return fs;
    }

    /// <summary>File.WriteAllText, but private from the start (see CreatePrivate).</summary>
    public static void WriteAllTextPrivate(string path, string text)
    {
        using var fs = CreatePrivate(path);
        using var w = new StreamWriter(fs, new UTF8Encoding(false));
        w.Write(text);
    }

    /// <summary>Creates the folder if needed; only the owner may enter it (Linux / macOS).</summary>
    public static void PrivateDir(string dir)
    {
        Directory.CreateDirectory(dir);
        if (OperatingSystem.IsWindows()) return;
        try { File.SetUnixFileMode(dir, DirMode700); } catch { }
    }

    /// <summary>
    /// At start: tightens what earlier versions created with the default rights (0644 / 0755) –
    /// the data folder (sessions, host keys, backups) and the session logs.
    /// </summary>
    public static void TightenExisting(params string[] extraDirs)
    {
        if (OperatingSystem.IsWindows()) return;
        foreach (var root in extraDirs.Prepend(DataDir))
        {
            try
            {
                if (!Directory.Exists(root)) continue;
                PrivateDir(root);
                foreach (var d in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)) PrivateDir(d);
                foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) PrivateFile(f);
            }
            catch { }
        }
    }

    public static T Load<T>(string file, Func<T> fallback)
    {
        try
        {
            var p = PathOf(file);
            if (!File.Exists(p)) return fallback();
            var json = File.ReadAllText(p, Encoding.UTF8);
            return JsonSerializer.Deserialize<T>(json, Opts) ?? fallback();
        }
        catch (Exception ex)
        {
            // Keep a copy of the broken file, never silently overwrite the user's data.
            try { File.Copy(PathOf(file), PathOf(file + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")), true); } catch { }
            LoadFailed?.Invoke($"{file}: {ex.Message}");
            return fallback();
        }
    }

    /// <summary>Held while a data file is written or read for a backup.</summary>
    public static readonly object FileLock = new();

    public static void Save<T>(string file, T data)
    {
        PrivateDir(DataDir);
        var p = PathOf(file);
        var tmp = p + ".tmp";
        lock (FileLock)
        {
            WriteAllTextPrivate(tmp, JsonSerializer.Serialize(data, Opts)); // 0600 from the start; the rename keeps it
            // Atomic replace: a crash mid-write cannot destroy the existing file.
            if (File.Exists(p)) File.Replace(tmp, p, p + ".bak");
            else File.Move(tmp, p);
        }
        Saved?.Invoke(file);
    }

    // Export files: same format, but empty (null) fields are left out to keep them short.
    static readonly JsonSerializerOptions ExportOpts = new(Opts)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>Writes JSON to any path (used by export). Null fields are omitted.</summary>
    public static void WriteJson<T>(string path, T data)
    {
        WriteAllTextPrivate(path, JsonSerializer.Serialize(data, ExportOpts));
    }

    /// <summary>Parses JSON text in the data files' format. Throws on invalid content.</summary>
    public static T? ParseJson<T>(string json) => JsonSerializer.Deserialize<T>(json, Opts);

    /// <summary>Reads JSON from any path (used by import). Throws on invalid content.</summary>
    public static T? ReadJson<T>(string path) =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(path, Encoding.UTF8), Opts);

    public static List<SessionEntry> LoadSessions() => Load("sessions.json", () => new List<SessionEntry>());
    public static void SaveSessions(List<SessionEntry> s) => Save("sessions.json", s);

    public static List<CommandEntry> LoadCommands() => Load("commands.json", BuiltInCommands.Create);
    public static void SaveCommands(List<CommandEntry> c) => Save("commands.json", c);

    public static List<KnownHost> LoadKnownHosts() => Load("known_hosts.json", () => new List<KnownHost>());
    public static void SaveKnownHosts(List<KnownHost> k) => Save("known_hosts.json", k);

    public static AppSettings LoadSettings() => Load("settings.json", () => new AppSettings());
    public static void SaveSettings(AppSettings s) => Save("settings.json", s);
}
