using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using Avalonia.Threading;

namespace HortonSSH.Services;

/// <summary>
/// Automatic backups of the data files (zip). Triggered by changes of sessions, commands and host keys,
/// merged over 1 minute, limited by the chosen frequency; the newest N backups are kept.
/// Restore is done at the next start (before anything is loaded), so nothing can overwrite it.
/// </summary>
public static class Backup
{
    /// <summary>Files whose change starts a backup.</summary>
    static readonly string[] Important = { "sessions.json", "commands.json", "known_hosts.json" };
    /// <summary>Files put into a backup.</summary>
    static readonly string[] All = { "sessions.json", "commands.json", "known_hosts.json", "settings.json" };
    const string Prefix = "HortonSSH-backup-";
    /// <summary>Backups made before the rename are listed too.</summary>
    const string OldPrefix = "SshDeck-backup-";
    const string RestoreMarker = "restore.pending";

    public static readonly (string Id, string Key)[] Intervals =
    {
        ("change", "Bk_IntChange"), ("hour", "Bk_IntHour"), ("day", "Bk_IntDay"), ("week", "Bk_IntWeek")
    };

    public static string DefaultFolder => Path.Combine(Storage.DataDir, "Backups");

    public static string Folder =>
        string.IsNullOrWhiteSpace(AppData.Settings.BackupFolder)
            ? DefaultFolder
            : Environment.ExpandEnvironmentVariables(AppData.Settings.BackupFolder);

    static TimeSpan MinGap => AppData.Settings.BackupInterval switch
    {
        "hour" => TimeSpan.FromHours(1),
        "day" => TimeSpan.FromDays(1),
        "week" => TimeSpan.FromDays(7),
        _ => TimeSpan.Zero
    };

    static DispatcherTimer? _timer;

    /// <summary>Called by Storage after a file was saved (any thread).</summary>
    public static void Changed(string file)
    {
        if (!Important.Contains(file, StringComparer.OrdinalIgnoreCase)) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (!AppData.Settings.BackupEnabled) return;
            if (!AppData.Settings.BackupPending)
            {
                AppData.Settings.BackupPending = true; // remembered even if the app is closed before the backup
                AppData.SaveSettings();
            }
            Schedule(TimeSpan.FromMinutes(1));       // merge quick changes into one backup
        });
    }

    /// <summary>At start: a backup left pending last time is done when it is due.</summary>
    public static void Startup()
    {
        if (AppData.Settings.BackupEnabled && AppData.Settings.BackupPending) Schedule(TimeSpan.FromMinutes(1));
    }

    /// <summary>At exit: do a pending backup now if it is due (otherwise it waits for the next start).</summary>
    public static void OnExit()
    {
        _timer?.Stop();
        if (AppData.Settings.BackupEnabled && AppData.Settings.BackupPending && Due) TryRun(force: false);
    }

    static bool Due => AppData.Settings.LastBackupAt is not { } last || DateTime.Now - last >= MinGap;

    static void Schedule(TimeSpan delay)
    {
        if (_timer == null)
        {
            _timer = new DispatcherTimer();
            _timer.Tick += (_, _) =>
            {
                _timer!.Stop();
                if (!AppData.Settings.BackupEnabled || !AppData.Settings.BackupPending) return;
                if (!Due && AppData.Settings.LastBackupAt is { } last) { Schedule(last + MinGap - DateTime.Now); return; }
                TryRun(force: false);
            };
        }
        _timer.Stop();
        _timer.Interval = delay < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : delay;
        _timer.Start();
    }

    static void TryRun(bool force)
    {
        try { RunNow(force); }
        catch (Exception ex) { Log(ex); }
    }

    /// <summary>
    /// Creates a backup now. Without force, nothing is written if the content is the same as in the last backup.
    /// Returns the zip path, or null if nothing changed.
    /// </summary>
    public static string? RunNow(bool force)
    {
        var st = AppData.Settings;
        var contents = new Dictionary<string, byte[]>();
        lock (Storage.FileLock)
        {
            foreach (var f in All)
            {
                var p = Path.Combine(Storage.DataDir, f);
                if (File.Exists(p)) contents[f] = File.ReadAllBytes(p);
            }
        }

        // Same content as last time (settings.json not counted): no new backup.
        string hash;
        using (var sha = SHA256.Create())
        {
            foreach (var f in Important)
                if (contents.TryGetValue(f, out var b)) sha.TransformBlock(b, 0, b.Length, null, 0);
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            hash = Convert.ToHexString(sha.Hash!);
        }
        if (!force && hash == st.BackupLastHash)
        {
            st.BackupPending = false;
            AppData.SaveSettings();
            return null;
        }

        string folder = Folder;
        string zip;
        try { zip = WriteZip(folder, contents); }
        catch (Exception ex) when (folder != DefaultFolder)
        {
            // Chosen folder not reachable (network drive, OneDrive offline): keep a local copy instead.
            Log(ex);
            folder = DefaultFolder;
            zip = WriteZip(folder, contents);
        }
        Prune(folder);

        st.BackupLastHash = hash;
        st.LastBackupAt = DateTime.Now;
        st.BackupPending = false;
        AppData.SaveSettings();
        return zip;
    }

    static string WriteZip(string folder, Dictionary<string, byte[]> contents)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"{Prefix}{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.zip");
        var tmp = path + ".tmp";
        using (var fs = Storage.CreatePrivate(tmp))
        using (var za = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            foreach (var (name, data) in contents)
            {
                var e = za.CreateEntry(name, CompressionLevel.Optimal);
                using var es = e.Open();
                es.Write(data, 0, data.Length);
            }
        }
        Storage.PrivateFile(tmp); // a backup holds the sessions and host keys
        File.Move(tmp, path, overwrite: true);
        return path;
    }

    /// <summary>Keeps the newest N backups in the folder.</summary>
    static void Prune(string folder)
    {
        int keep = Math.Clamp(AppData.Settings.BackupKeep, 1, 100);
        foreach (var old in List(folder).Skip(keep))
        {
            try { File.Delete(old); } catch { }
        }
    }

    /// <summary>Backups in a folder, newest first.</summary>
    public static List<string> List(string? folder = null)
    {
        folder ??= Folder;
        if (!Directory.Exists(folder)) return new();
        return Directory.GetFiles(folder, Prefix + "*.zip")
            .Concat(Directory.GetFiles(folder, OldPrefix + "*.zip"))
            .OrderByDescending(f => Path.GetFileName(f)[(Path.GetFileName(f).StartsWith(Prefix) ? Prefix.Length : OldPrefix.Length)..])
            .ToList();
    }

    // ---------- restore ----------

    /// <summary>Saves the current state, then marks the zip to be restored at the next start.</summary>
    /// <summary>
    /// Before a restore: connections in the backup whose startup command or tunnels differ from the ones
    /// in use now ("name: what"). Like an import, these are shown for approval – a backup file from
    /// someone else could bring commands that run at every login.
    /// </summary>
    public static List<string> RiskyIn(string zip)
    {
        var result = new List<string>();
        using var za = ZipFile.OpenRead(zip);
        var e = za.GetEntry("sessions.json");
        if (e == null) return result;
        if (e.Length > 50_000_000) throw new InvalidDataException("sessions.json is too large");
        using var r = new StreamReader(e.Open());
        var sessions = Storage.ParseJson<List<HortonSSH.Models.SessionEntry>>(r.ReadToEnd()) ?? new();
        foreach (var s in sessions)
        {
            var now = AppData.Sessions.FirstOrDefault(x => x.Id == s.Id);
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(s.StartupCommand) && s.StartupCommand != now?.StartupCommand)
                parts.Add(s.StartupCommand.Trim());
            var tunnels = string.Join(", ", s.Tunnels.Where(t => t.IsValid).Select(t => t.ToString()));
            var tunnelsNow = now == null ? "" : string.Join(", ", now.Tunnels.Where(t => t.IsValid).Select(t => t.ToString()));
            if (tunnels.Length > 0 && tunnels != tunnelsNow) parts.Add(tunnels);
            if (parts.Count > 0) result.Add($"{s.Name}: {string.Join(" | ", parts)}");
        }
        return result;
    }

    public static void ScheduleRestore(string zip)
    {
        using (var za = ZipFile.OpenRead(zip))
            if (!Important.Any(f => za.GetEntry(f) != null))
                throw new InvalidDataException("not a Horton SSH backup");
        RunNow(force: true); // the current state is not lost
        File.WriteAllText(Path.Combine(Storage.DataDir, RestoreMarker), zip);
    }

    /// <summary>Result of the restore done at this start, shown when the window opens. Null = none.</summary>
    public static string? RestoreMessage { get; private set; }

    /// <summary>Called at start, before the data is loaded. Settings are not restored (only sessions, commands, host keys).</summary>
    public static void ApplyPendingRestore()
    {
        var marker = Path.Combine(Storage.DataDir, RestoreMarker);
        if (!File.Exists(marker)) return;
        var zip = File.ReadAllText(marker).Trim();
        try
        {
            using var za = ZipFile.OpenRead(zip);
            foreach (var f in Important)
            {
                var e = za.GetEntry(f);
                if (e == null) continue;
                var target = Path.Combine(Storage.DataDir, f);
                e.ExtractToFile(target + ".restore", overwrite: true);
                File.Move(target + ".restore", target, overwrite: true);
            }
            RestoreMessage = Loc.T("Bk_Restored", Path.GetFileName(zip));
        }
        catch (Exception ex)
        {
            Log(ex);
            RestoreMessage = Loc.T("Bk_RestoreFailed", ex.Message);
        }
        finally
        {
            try { File.Delete(marker); } catch { }
        }
    }

    static void Log(Exception ex)
    {
        try
        {
            Storage.PrivateDir(Storage.DataDir);
            File.AppendAllText(Path.Combine(Storage.DataDir, "error.log"), $"[{DateTime.Now:s}] backup: {ex}\n\n");
        }
        catch { }
    }
}
