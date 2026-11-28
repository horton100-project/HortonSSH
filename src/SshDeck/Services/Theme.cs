using System.Windows;
using Microsoft.Win32;

namespace SshDeck.Services;

/// <summary>
/// Light / dark mode. Uses WPF's built-in Fluent theme (Application.ThemeMode),
/// which restyles every control and the window title bar. The terminal (xterm.js)
/// follows via the Changed event.
/// </summary>
public static class Theme
{
    public static readonly string[] Modes = { "System", "Dark", "Light" };

    public static string Current { get; private set; } = "System";

    /// <summary>Raised on the UI thread when the effective theme may have changed.</summary>
    public static event Action? Changed;

    public static bool IsDark => Current switch
    {
        "Dark" => true,
        "Light" => false,
        _ => SystemIsDark()
    };

    public static void Apply(string mode)
    {
        if (!Modes.Contains(mode)) mode = "System";
        Current = mode;
        Application.Current.ThemeMode = mode switch
        {
            "Dark" => ThemeMode.Dark,
            "Light" => ThemeMode.Light,
            _ => ThemeMode.System
        };
        Changed?.Invoke();
    }

    /// <summary>Follow Windows when it switches light/dark while the app runs (System mode).</summary>
    public static void WatchSystem()
    {
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General && Current == "System")
                Application.Current?.Dispatcher.InvokeAsync(() => Changed?.Invoke());
        };
    }

    static bool SystemIsDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }
}
