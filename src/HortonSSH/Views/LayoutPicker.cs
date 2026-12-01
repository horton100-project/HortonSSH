using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using HortonSSH.Services;
using HortonSSH.Views.Layouts;

namespace HortonSSH.Views;

/// <summary>
/// First start (once): the layouts side by side with a small sketch of each; a click chooses.
/// Can be changed any time in View > Layout.
/// </summary>
public static class LayoutPicker
{
    /// <summary>The chosen layout id, or null if the window was closed without a choice.</summary>
    public static async Task<string?> Ask(Window owner)
    {
        string? chosen = null;
        var win = new Window
        {
            Title = Loc.T("Lp_Title"),
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };

        var tiles = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 16, 0, 0) };
        foreach (var id in MainLayout.Ids)
        {
            var lid = id;
            var text = new StackPanel { Spacing = 6 };
            text.Children.Add(Preview(lid));
            text.Children.Add(new TextBlock { Text = Loc.T("Layout_" + lid), FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            text.Children.Add(new TextBlock { Text = Loc.T("Lp_" + lid), FontSize = 12, Opacity = 0.8, TextWrapping = TextWrapping.Wrap });
            var tile = new Button
            {
                Width = 224, Padding = new Thickness(12), VerticalAlignment = VerticalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Top, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = text
            };
            tile.Click += (_, _) => { chosen = lid; win.Close(); };
            tiles.Children.Add(tile);
        }

        var root = new StackPanel { Margin = new Thickness(24) };
        root.Children.Add(new TextBlock { Text = Loc.T("Lp_Title"), FontSize = 20, FontWeight = FontWeight.SemiBold });
        root.Children.Add(new TextBlock { Text = Loc.T("Lp_Text"), TextWrapping = TextWrapping.Wrap, MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) });
        root.Children.Add(tiles);
        win.Content = root;

        await win.ShowDialog(owner);
        return chosen;
    }

    // ---------- small sketches of the layouts (fixed colors: they show the look, not the current theme) ----------

    const double W = 200, H = 120;

    static Control Preview(string id)
    {
        var c = new Canvas { Width = W, Height = H };
        switch (id)
        {
            case MainLayout.Fluent:
                R(c, 0, 0, W, H, "#16181C");
                R(c, 6, 4, 30, 5, "#5C636B", 2);
                R(c, 72, 3, 56, 8, "#2B3036", 3);
                R(c, 150, 4, 44, 6, "#2B3036", 2);
                R(c, 6, 16, 48, 98, "#23272D", 5);
                R(c, 10, 21, 40, 7, "#3F6680", 3);
                for (int i = 0; i < 5; i++) R(c, 10, 33 + i * 9, 34 - i % 2 * 8, 4, "#4A525B", 2);
                R(c, 58, 16, 94, 98, "#23272D", 5);
                R(c, 62, 26, 86, 84, "#0F1114", 2);
                Term(c, 66, 31, "#3FB950");
                R(c, 156, 16, 38, 98, "#23272D", 5);
                for (int i = 0; i < 4; i++) R(c, 160, 22 + i * 14, 30, 10, "#2B3036", 3);
                break;

            case MainLayout.Cards:
                R(c, 0, 0, W, H, "#EEF1F4");
                R(c, 0, 0, 18, H, "#17212B");
                R(c, 4, 5, 10, 10, "#3F6680", 3);
                for (int i = 0; i < 3; i++) R(c, 6, 24 + i * 12, 6, 6, "#9FB0C0", 2);
                R(c, 24, 4, 40, 5, "#9AA4AE", 2);
                R(c, 22, 14, 62, 100, "#F7F9FB", 7);
                R(c, 26, 18, 54, 8, "#3F6680", 3);
                for (int i = 0; i < 5; i++)
                {
                    R(c, 26, 31 + i * 16, 54, 13, "#FFFFFF", 4);
                    R(c, 28, 33 + i * 16, 9, 9, i == 1 ? "#E0503F" : "#E3ECF3", 3);
                    R(c, 40, 35 + i * 16, 30, 3, "#5B6673", 1);
                }
                R(c, 88, 14, 72, 100, "#10161D", 7);
                Term(c, 93, 21, "#56D364");
                R(c, 164, 14, 32, 100, "#FFFFFF", 7);
                for (int i = 0; i < 4; i++) R(c, 167, 20 + i * 13, 26, 10, "#F0F3F6", 3);
                break;

            case MainLayout.Compact:
                R(c, 0, 0, W, H, "#181A1F");
                R(c, 0, 0, W, 9, "#121418");
                R(c, 60, 2, 70, 5, "#1F2228", 2);
                R(c, 0, 9, 12, 101, "#121418");
                for (int i = 0; i < 4; i++) R(c, 3, 14 + i * 10, 6, 6, i == 0 ? "#D0D4DA" : "#5A606A", 1);
                R(c, 12, 9, 52, 101, "#1B1E23");
                for (int i = 0; i < 7; i++) R(c, 16 + (i % 3 == 0 ? 0 : 5), 14 + i * 6, 30, 3, i == 2 ? "#6A93AB" : "#4A505A", 1);
                R(c, 12, 62, 52, 1, "#2A2F36");
                for (int i = 0; i < 5; i++) R(c, 16, 67 + i * 7, 40, 3, "#4A505A", 1);
                R(c, 64, 9, W - 64, 101, "#0E1013");
                R(c, 132, 9, 1, 101, "#262A31");
                Term(c, 68, 14, "#3FB950");
                Term(c, 137, 14, "#E3B341", 0.8);
                R(c, 0, 110, W, 10, "#3F6680");
                R(c, 4, 113, 60, 4, "#D8E4EC", 1);
                break;

            default: // classic
                R(c, 0, 0, W, H, "#1F1F1F");
                R(c, 0, 0, W, 8, "#2B2B2B");
                for (int i = 0; i < 5; i++) R(c, 4 + i * 18, 2, 14, 4, "#6B6B6B", 1);
                R(c, 0, 8, W, 13, "#252525");
                R(c, 4, 11, 26, 7, "#3A3A3A", 2);
                R(c, 34, 11, 50, 7, "#141414", 2);
                R(c, 160, 11, 34, 7, "#3A3A3A", 2);
                R(c, 4, 25, 46, 91, "#262626");
                for (int i = 0; i < 7; i++) R(c, 8 + (i % 3 == 0 ? 0 : 5), 29 + i * 7, 30, 3, "#555555", 1);
                R(c, 54, 25, 102, 91, "#0C0C0C");
                Term(c, 58, 30, "#3FB950");
                R(c, 160, 25, 36, 91, "#262626");
                for (int i = 0; i < 5; i++) R(c, 163, 29 + i * 10, 28, 6, "#333333", 1);
                break;
        }
        return new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = c, BorderThickness = new Thickness(1), BorderBrush = new ImmutableSolidColorBrush(Color.Parse("#40808080")) };
    }

    /// <summary>A few lines of "terminal": a colored prompt and grey output.</summary>
    static void Term(Canvas c, double x, double y, string prompt, double scale = 1)
    {
        double[] widths = { 40, 52, 34, 46, 28, 50, 22 };
        for (int i = 0; i < widths.Length; i++)
        {
            bool isPrompt = i % 3 == 0;
            R(c, x, y + i * 7, (isPrompt ? 18 : widths[i]) * scale, 3, isPrompt ? prompt : "#7C838C", 1);
            if (isPrompt) R(c, x + 20 * scale, y + i * 7, 20 * scale, 3, "#C9CED4", 1);
        }
    }

    static void R(Canvas c, double x, double y, double w, double h, string color, double radius = 0)
    {
        var b = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(radius), Background = new ImmutableSolidColorBrush(Color.Parse(color)) };
        Canvas.SetLeft(b, x);
        Canvas.SetTop(b, y);
        c.Children.Add(b);
    }
}
