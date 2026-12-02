using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using HortonSSH.Services;

namespace HortonSSH.Views;

/// <summary>
/// Help > Keyboard shortcuts: a table of the commands and their keys, which can be changed – click a key,
/// press the new combination (Esc cancels). Conflicts are shown and block saving. Below: the fixed keys.
/// Returns true when something was saved.
/// </summary>
public static class ShortcutsDialog
{
    static readonly IBrush CapBackground = new ImmutableSolidColorBrush(Color.Parse("#246A93AB"));
    static readonly IBrush CapBorder = new ImmutableSolidColorBrush(Color.Parse("#806A93AB"));
    static readonly IBrush CapActive = new ImmutableSolidColorBrush(Color.Parse("#E0A040"));
    static readonly IBrush Conflict = new ImmutableSolidColorBrush(Color.Parse("#E0503F"));
    static readonly FontFamily Mono = new("Cascadia Mono, Consolas, DejaVu Sans Mono, Menlo, monospace");

    public static async Task<bool> Open(Window owner)
    {
        // What the editor shows: id -> gesture ("" = none)
        var pending = Keymap.All.ToDictionary(c => c.Id, c => Keymap.Get(c.Id));
        var caps = new Dictionary<string, Button>();
        string? capturing = null;
        bool saved = false;

        var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.8, Margin = new Thickness(0, 10, 0, 0) };
        var save = new Button { Content = Loc.T("Km_Save"), IsDefault = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };

        void Refresh()
        {
            var dupes = pending.Values.Where(g => g.Length > 0)
                .GroupBy(g => g, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)
                .Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var (id, cap) in caps)
            {
                var g = pending[id];
                cap.Content = id == capturing ? Loc.T("Km_Press") : g.Length > 0 ? g : "—";
                cap.BorderBrush = id == capturing ? CapActive : dupes.Contains(g) ? Conflict : CapBorder;
                cap.BorderThickness = new Thickness(id == capturing || dupes.Contains(g) ? 2 : 1);
            }
            save.IsEnabled = dupes.Count == 0 && capturing == null;
            hint.Text = capturing != null ? Loc.T("Km_CaptureHint")
                : dupes.Count > 0 ? Loc.T("Km_Conflict", string.Join(", ", dupes))
                : Loc.T("Km_Hint");
            hint.Foreground = dupes.Count > 0 && capturing == null ? Conflict : null;
        }

        var table = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto") };
        foreach (var c in Keymap.All)
        {
            var id = c.Id;
            int row = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

            var label = new TextBlock { Text = Loc.T(c.LabelKey), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 12, 3) };
            var cap = new Button
            {
                MinWidth = 170, Padding = new Thickness(10, 3), Margin = new Thickness(0, 3),
                Background = CapBackground, BorderBrush = CapBorder, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5), FontFamily = Mono, FontSize = 12.5,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            ToolTip.SetTip(cap, Loc.T("Km_ClickToChange"));
            cap.Click += (_, _) => { capturing = id; Refresh(); };
            caps[id] = cap;

            var reset = new Button { Content = "↺", MinWidth = 32, Margin = new Thickness(6, 3, 0, 3), HorizontalContentAlignment = HorizontalAlignment.Center };
            ToolTip.SetTip(reset, Loc.T("Km_Reset", c.Default));
            reset.Click += (_, _) => { pending[id] = c.Default; capturing = null; Refresh(); };
            var clear = new Button { Content = "✕", MinWidth = 32, Margin = new Thickness(4, 3, 0, 3), HorizontalContentAlignment = HorizontalAlignment.Center };
            ToolTip.SetTip(clear, Loc.T("Km_Clear"));
            clear.Click += (_, _) => { pending[id] = ""; capturing = null; Refresh(); };

            Grid.SetRow(label, row);
            Grid.SetRow(cap, row); Grid.SetColumn(cap, 1);
            Grid.SetRow(reset, row); Grid.SetColumn(reset, 2);
            Grid.SetRow(clear, row); Grid.SetColumn(clear, 3);
            table.Children.Add(label);
            table.Children.Add(cap);
            table.Children.Add(reset);
            table.Children.Add(clear);
        }

        var body = new StackPanel { Spacing = 2 };
        body.Children.Add(table);
        body.Children.Add(hint);
        body.Children.Add(new TextBlock { Text = Loc.T("Km_FixedTitle"), FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 16, 0, 4) });
        body.Children.Add(new TextBlock { Text = Loc.T("Km_Fixed"), TextWrapping = TextWrapping.Wrap, Opacity = 0.85 });

        var defaults = new Button { Content = Loc.T("Km_Defaults") };
        var cancel = new Button { Content = Loc.T("Btn_Cancel"), IsCancel = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        var bar = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        DockPanel.SetDock(defaults, Dock.Left);
        bar.Children.Add(defaults);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        right.Children.Add(save);
        right.Children.Add(cancel);
        bar.Children.Add(right);

        var root = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(bar, Dock.Bottom);
        root.Children.Add(bar);
        root.Children.Add(new ScrollViewer { Content = body, MaxHeight = 640 });

        var w = new Window
        {
            Title = Loc.T("Mn_Shortcuts"),
            Width = 620,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = root
        };

        // While a key is being captured, every key goes here first (also Tab, which would move the focus).
        w.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (capturing == null) return;
            e.Handled = true;
            if (e.Key == Key.Escape) { capturing = null; Refresh(); return; }
            if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt
                or Key.LWin or Key.RWin) return; // wait for the key itself
            var g = Keymap.Format(e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt), e.Key);
            if (g == null) { hint.Text = Loc.T("Km_NotAllowed"); return; }
            pending[capturing] = g;
            capturing = null;
            Refresh();
        }, RoutingStrategies.Tunnel);

        defaults.Click += (_, _) =>
        {
            foreach (var c in Keymap.All) pending[c.Id] = c.Default;
            capturing = null;
            Refresh();
        };
        cancel.Click += (_, _) => w.Close();
        save.Click += (_, _) =>
        {
            AppData.Settings.KeyBindings = Keymap.All
                .Where(c => !string.Equals(pending[c.Id], c.Default, StringComparison.OrdinalIgnoreCase))
                .ToDictionary(c => c.Id, c => pending[c.Id]);
            AppData.SaveSettings();
            saved = true;
            w.Close();
        };

        Refresh();
        await w.ShowDialog(owner);
        return saved;
    }
}
