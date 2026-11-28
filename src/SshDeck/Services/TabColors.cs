using System.Windows.Media;

namespace SshDeck.Services;

/// <summary>The color marks offered for tabs (production / test / ...).</summary>
public static class TabColors
{
    /// <summary>Hex (null = none) and the language key of its name.</summary>
    public static readonly (string? Hex, string Key)[] All =
    {
        (null, "Tab_ColorNone"),
        ("#E53935", "Tab_ColorRed"),
        ("#FB8C00", "Tab_ColorOrange"),
        ("#FDD835", "Tab_ColorYellow"),
        ("#43A047", "Tab_ColorGreen"),
        ("#1E88E5", "Tab_ColorBlue"),
        ("#8E24AA", "Tab_ColorPurple"),
    };

    public static Brush? Brush(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        try
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }
        catch { return null; }
    }
}
