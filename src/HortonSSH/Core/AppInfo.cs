using System.IO;

namespace HortonSSH.Services;

/// <summary>Name of the program as shown to the user, and the move from the old name (SshDeck).</summary>
public static class AppInfo
{
    /// <summary>Visible name (window title, message boxes).</summary>
    public const string Name = "Horton SSH";
    /// <summary>Name used for folders and files (no space).</summary>
    public const string FolderName = "HortonSSH";
    /// <summary>The earlier name of the program; its data is taken over once.</summary>
    public const string OldFolderName = "SshDeck";

    /// <summary>
    /// First start after the rename: copies %APPDATA%\SshDeck (sessions, commands, host keys, settings, backups)
    /// to %APPDATA%\HortonSSH and moves Documents\SshDeck (session logs) to Documents\HortonSSH.
    /// The old data folder is left in place as a safety copy. Runs before anything is loaded.
    /// </summary>
    public static void MigrateFromOldName()
    {
        try
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var oldDir = Path.Combine(appData, OldFolderName);
            var newDir = Storage.DataDir;
            bool newHasData = File.Exists(Path.Combine(newDir, "settings.json")) || File.Exists(Path.Combine(newDir, "sessions.json"));
            if (Directory.Exists(oldDir) && !newHasData)
            {
                CopyDir(oldDir, newDir);
                File.WriteAllText(Path.Combine(oldDir, "MOVED-TO-HortonSSH.txt"),
                    $"SshDeck was renamed to Horton SSH. The data was copied to {newDir} on {DateTime.Now:yyyy-MM-dd HH:mm}.\r\n" +
                    $"Az SshDeck új neve Horton SSH. Az adatok átkerültek ide: {newDir} ({DateTime.Now:yyyy-MM-dd HH:mm}).\r\n" +
                    "This folder is no longer used and can be deleted. / Ez a mappa már nem használt, törölhető.\r\n");
            }
        }
        catch (Exception ex) { Log("data folder", ex); }

        try
        {
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var oldDocs = Path.Combine(docs, OldFolderName);
            var newDocs = Path.Combine(docs, FolderName);
            if (Directory.Exists(oldDocs) && !Directory.Exists(newDocs))
                Directory.Move(oldDocs, newDocs);
        }
        catch (Exception ex) { Log("log folder", ex); }
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from))
        {
            var dest = Path.Combine(to, Path.GetFileName(f));
            if (!File.Exists(dest)) File.Copy(f, dest);
        }
        foreach (var d in Directory.GetDirectories(from))
            CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    static void Log(string what, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Storage.DataDir);
            File.AppendAllText(Path.Combine(Storage.DataDir, "error.log"), $"[{DateTime.Now:s}] migration ({what}): {ex}\n\n");
        }
        catch { }
    }
}
