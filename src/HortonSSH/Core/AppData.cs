using HortonSSH.Models;

namespace HortonSSH.Services;

/// <summary>In-memory copy of everything the user saved. Loaded once at startup.</summary>
public static class AppData
{
    public static List<SessionEntry> Sessions { get; private set; } = new();
    public static List<CommandEntry> Commands { get; private set; } = new();
    public static List<KnownHost> KnownHosts { get; private set; } = new();
    public static AppSettings Settings { get; private set; } = new();

    /// <summary>Step 1: settings (language, theme) – before the UI language is applied.</summary>
    public static void LoadSettings() => Settings = Storage.LoadSettings();

    /// <summary>Step 2: sessions, commands, host keys – after the language is applied.</summary>
    public static void LoadData()
    {
        Sessions = Storage.LoadSessions();
        Commands = Storage.LoadCommands();
        KnownHosts = Storage.LoadKnownHosts();
        if (BuiltInCommands.Relocalize(Commands)) SaveCommands();
    }

    public static void SaveSessions() => Storage.SaveSessions(Sessions);
    public static void SaveCommands() => Storage.SaveCommands(Commands);
    public static void SaveKnownHosts() => Storage.SaveKnownHosts(KnownHosts);
    public static void SaveSettings() => Storage.SaveSettings(Settings);

    public static IEnumerable<string> SessionGroups() =>
        Sessions.Select(s => s.Group).Where(g => !string.IsNullOrWhiteSpace(g)).Distinct().OrderBy(g => g);

    public static IEnumerable<string> CommandGroups() =>
        Commands.Select(c => c.Group).Where(g => !string.IsNullOrWhiteSpace(g)).Distinct().OrderBy(g => g);
}
