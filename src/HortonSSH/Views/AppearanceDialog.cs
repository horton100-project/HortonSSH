using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using HortonSSH.Services;

namespace HortonSSH.Views;

/// <summary>Terminal font, size, color scheme and cursor. Changes are shown live; Cancel restores them.</summary>
public sealed class AppearanceDialog : Window
{
    sealed record Choice(string Value, string Name) { public override string ToString() => Name; }

    readonly Action _apply;
    readonly (string Font, int Size, string Scheme, string Cursor, bool Blink) _original;
    readonly ComboBox _font = new() { HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 360, Margin = new Thickness(0, 0, 0, 8) };
    readonly AutoCompleteBox _size = new() { FilterMode = AutoCompleteFilterMode.None, MinimumPrefixLength = 0, Width = 90, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
    readonly ComboBox _scheme = new() { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 8) };
    readonly ComboBox _cursor = new() { Width = 160, Margin = new Thickness(0, 0, 12, 0) };
    readonly CheckBox _blink = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly Border _preview = new() { CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 8), Margin = new Thickness(0, 4, 0, 0) };
    bool _loading = true, _ok;

    public AppearanceDialog() : this(() => { }) { } // for the XAML previewer

    AppearanceDialog(Action apply)
    {
        _apply = apply;
        var st = AppData.Settings;
        _original = (st.TerminalFont, st.FontSize, st.TerminalScheme, st.CursorStyle, st.CursorBlink);

        Title = Loc.T("App_Title");
        Width = 560;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var g = new Grid { Margin = new Thickness(16), ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        int row = 0;
        void Add(string labelKey, Control control)
        {
            g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var l = new TextBlock { Text = Loc.T(labelKey), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 8) };
            Grid.SetRow(l, row);
            Grid.SetRow(control, row);
            Grid.SetColumn(control, 1);
            g.Children.Add(l);
            g.Children.Add(control);
            row++;
        }

        // A plain drop-down of the installed fixed-width fonts (the saved one first if it is not among them).
        var fonts = MonospaceFonts();
        if (!fonts.Contains(st.TerminalFont, StringComparer.OrdinalIgnoreCase)) fonts.Insert(0, st.TerminalFont);
        _font.ItemsSource = fonts;
        _font.SelectedItem = fonts.First(f => f.Equals(st.TerminalFont, StringComparison.OrdinalIgnoreCase));
        Add("App_Font", _font);

        _size.ItemsSource = new[] { "10", "11", "12", "13", "14", "15", "16", "18", "20", "22", "24" };
        _size.Text = st.FontSize.ToString();
        Add("App_Size", _size);

        var schemes = new List<Choice> { new(TerminalSchemes.Auto, Loc.T("App_SchemeAuto")) };
        schemes.AddRange(TerminalSchemes.All.Select(s => new Choice(s.Id, s.Name)));
        _scheme.ItemsSource = schemes;
        _scheme.SelectedIndex = Math.Max(0, schemes.FindIndex(c => c.Value == st.TerminalScheme));
        Add("App_Scheme", _scheme);

        var cursors = new[] { new Choice("block", Loc.T("App_CurBlock")), new Choice("bar", Loc.T("App_CurBar")), new Choice("underline", Loc.T("App_CurUnderline")) };
        _cursor.ItemsSource = cursors;
        _cursor.SelectedIndex = Math.Max(0, Array.FindIndex(cursors, c => c.Value == st.CursorStyle));
        _blink.Content = Loc.T("App_Blink");
        _blink.IsChecked = st.CursorBlink;
        var cur = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        cur.Children.Add(_cursor);
        cur.Children.Add(_blink);
        Add("App_Cursor", cur);

        g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        Grid.SetRow(_preview, row);
        Grid.SetColumnSpan(_preview, 2);
        g.Children.Add(_preview);
        row++;

        g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 14, 0, 0) };
        var ok = new Button { Content = Loc.T("Btn_OK"), IsDefault = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        var cancel = new Button { Content = Loc.T("Btn_Cancel"), IsCancel = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        ok.Click += (_, _) => { Push(); AppData.SaveSettings(); _ok = true; Close(); };
        cancel.Click += (_, _) => Close();
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        Grid.SetRow(buttons, row);
        Grid.SetColumnSpan(buttons, 2);
        g.Children.Add(buttons);

        Content = g;

        // Live preview on every change
        _font.SelectionChanged += (_, _) => Push();
        _size.TextChanged += (_, _) => Push();
        _scheme.SelectionChanged += (_, _) => Push();
        _cursor.SelectionChanged += (_, _) => Push();
        _blink.IsCheckedChanged += (_, _) => Push();
        Closed += (_, _) => { if (!_ok) Restore(); };

        _loading = false;
        UpdatePreview();
    }

    /// <summary>Current dialog values -> settings -> open terminals.</summary>
    void Push()
    {
        if (_loading) return;
        var st = AppData.Settings;
        var font = ((_font.SelectedItem as string) ?? "").Trim();
        if (font.Length > 0) st.TerminalFont = font;
        if (int.TryParse((_size.Text ?? "").Trim(), out var size)) st.FontSize = Math.Clamp(size, 8, 32);
        if (_scheme.SelectedItem is Choice s) st.TerminalScheme = s.Value;
        if (_cursor.SelectedItem is Choice c) st.CursorStyle = c.Value;
        st.CursorBlink = _blink.IsChecked == true;
        UpdatePreview();
        _apply();
    }

    void Restore()
    {
        var st = AppData.Settings;
        (st.TerminalFont, st.FontSize, st.TerminalScheme, st.CursorStyle, st.CursorBlink) = _original;
        _apply();
    }

    static IBrush B(string hex)
    {
        var (r, g, b) = TerminalSchemes.Rgb(hex);
        return new ImmutableSolidColorBrush(Color.FromRgb(r, g, b));
    }

    /// <summary>A small sample: prompt text in the scheme's colors and the 16 ANSI colors.</summary>
    void UpdatePreview()
    {
        var sch = TerminalSchemes.Effective();
        var ff = new FontFamily(AppData.Settings.TerminalFont + ", Cascadia Mono, Consolas, DejaVu Sans Mono, Menlo, monospace");
        var sp = new StackPanel();
        var line = new TextBlock
        {
            FontFamily = ff, FontSize = AppData.Settings.FontSize, Margin = new Thickness(0, 0, 0, 6),
            Inlines = new InlineCollection
            {
                new Run("root@guinness") { Foreground = B(sch.Colors["green"]) },
                new Run(":") { Foreground = B(sch.Foreground) },
                new Run("~") { Foreground = B(sch.Colors["blue"]) },
                new Run("# samba-tool drs showrepl") { Foreground = B(sch.Foreground) }
            }
        };
        sp.Children.Add(line);
        var colors = new WrapPanel();
        foreach (var name in new[] { "black", "red", "green", "yellow", "blue", "magenta", "cyan", "white",
                                     "brightBlack", "brightRed", "brightGreen", "brightYellow", "brightBlue", "brightMagenta", "brightCyan", "brightWhite" })
            colors.Children.Add(new Border { Width = 22, Height = 14, Margin = new Thickness(0, 0, 4, 4), CornerRadius = new CornerRadius(2), Background = B(sch.Colors[name]) });
        sp.Children.Add(colors);
        _preview.Background = B(sch.Background);
        _preview.Child = sp;
    }

    /// <summary>Installed fixed-width fonts: well-known ones plus names that say "Mono" / "Code" / "Console".</summary>
    static List<string> MonospaceFonts()
    {
        string[] known =
        {
            "Cascadia Mono", "Cascadia Code", "Consolas", "Courier New", "Lucida Console", "DejaVu Sans Mono", "Liberation Mono",
            "Ubuntu Mono", "Noto Sans Mono", "Fira Code", "Fira Mono", "JetBrains Mono", "Source Code Pro", "Hack", "Menlo", "Monaco",
            "SF Mono", "Inconsolata", "Roboto Mono", "IBM Plex Mono", "Droid Sans Mono"
        };
        var installed = new List<string>();
        try { installed = FontManager.Current.SystemFonts.Select(f => f.Name).ToList(); } catch { }
        return installed
            .Where(n => known.Contains(n, StringComparer.OrdinalIgnoreCase)
                        || n.Contains("Mono", StringComparison.OrdinalIgnoreCase)
                        || n.Contains("Code", StringComparison.OrdinalIgnoreCase)
                        || n.Contains("Console", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static Task Show(Window owner, Action apply) => new AppearanceDialog(apply).ShowDialog(owner);
}
