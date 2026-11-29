using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace HortonSSH.Services;

/// <summary>Light / dark mode (or follow the system) and the logo's steel blue as accent color.</summary>
public static class AppTheme
{
    public static readonly string[] Modes = { "System", "Dark", "Light" };

    public static string Current { get; private set; } = "System";

    /// <summary>Raised on the UI thread when the effective theme may have changed.</summary>
    public static event Action? Changed;

    public static bool IsDark => Application.Current?.ActualThemeVariant == ThemeVariant.Dark;

    /// <summary>Fluent theme with the Horton SSH accent (darker shade on light, lighter on dark).</summary>
    public static FluentTheme Create()
    {
        var t = new FluentTheme();
        t.Palettes[ThemeVariant.Light] = new ColorPaletteResources { Accent = Color.Parse("#3F6680") };
        t.Palettes[ThemeVariant.Dark] = new ColorPaletteResources { Accent = Color.Parse("#6A93AB") };
        return t;
    }

    public static void Watch(Application app) =>
        app.ActualThemeVariantChanged += (_, _) => Changed?.Invoke();

    public static void Apply(string mode)
    {
        if (!Modes.Contains(mode)) mode = "System";
        Current = mode;
        Application.Current!.RequestedThemeVariant = mode switch
        {
            "Dark" => ThemeVariant.Dark,
            "Light" => ThemeVariant.Light,
            _ => ThemeVariant.Default
        };
        Changed?.Invoke();
    }
}
