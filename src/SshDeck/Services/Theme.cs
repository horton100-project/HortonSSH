using System.Windows;
using System.Windows.Media;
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
        ApplyAccent();
        Changed?.Invoke();
    }

    // ---------- accent color: steel blue of the Horton logo, instead of the Windows accent ----------

    static readonly Color Accent = Rgb(0x4D, 0x79, 0x92);
    static readonly Color Light1 = Rgb(0x6A, 0x93, 0xAB), Light2 = Rgb(0x8D, 0xB0, 0xC4), Light3 = Rgb(0xB5, 0xCD, 0xDB);
    static readonly Color Dark1 = Rgb(0x3F, 0x66, 0x80), Dark2 = Rgb(0x2F, 0x50, 0x66), Dark3 = Rgb(0x21, 0x3A, 0x4B);

    static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);
    static Color WithAlpha(Color c, double a) => Color.FromArgb((byte)(a * 255), c.R, c.G, c.B);

    static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>
    /// Puts the logo colors over the accent resources of the Fluent theme. Keys set directly in
    /// Application.Resources win over the theme dictionary, so buttons, check boxes, selections and
    /// focus lines take the steel blue. The brushes differ for dark and light mode (like in Windows).
    /// </summary>
    static void ApplyAccent()
    {
        var r = Application.Current.Resources;
        r["SystemAccentColor"] = Accent;
        r["SystemAccentColorLight1"] = Light1; r["SystemAccentColorLight2"] = Light2; r["SystemAccentColorLight3"] = Light3;
        r["SystemAccentColorDark1"] = Dark1; r["SystemAccentColorDark2"] = Dark2; r["SystemAccentColorDark3"] = Dark3;
        r["SystemAccentColorPrimary"] = Accent;
        r["SystemAccentColorSecondary"] = IsDark ? Light1 : Dark1;
        r["SystemAccentColorTertiary"] = IsDark ? Light2 : Dark2;

        bool dark = IsDark;
        var fill = dark ? Light2 : Dark1;
        r["AccentFillColorDefaultBrush"] = Frozen(fill);
        r["AccentFillColorSecondaryBrush"] = Frozen(WithAlpha(fill, 0.9));
        r["AccentFillColorTertiaryBrush"] = Frozen(WithAlpha(fill, 0.8));
        r["AccentTextFillColorPrimaryBrush"] = Frozen(dark ? Light3 : Dark2);
        r["AccentTextFillColorSecondaryBrush"] = Frozen(dark ? Light3 : Dark3);
        r["AccentTextFillColorTertiaryBrush"] = Frozen(dark ? Light2 : Dark1);
        r["SystemAccentColorPrimaryBrush"] = Frozen(Accent);
        r["SystemAccentColorSecondaryBrush"] = Frozen(dark ? Light1 : Dark1);
        r["SystemAccentColorTertiaryBrush"] = Frozen(dark ? Light2 : Dark2);
    }

    /// <summary>Follow Windows when it switches light/dark while the app runs (System mode).</summary>
    public static void WatchSystem()
    {
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General && Current == "System")
                Application.Current?.Dispatcher.InvokeAsync(() => { ApplyAccent(); Changed?.Invoke(); });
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
