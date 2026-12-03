using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace HortonSSH.Views.Layouts;

/// <summary>
/// The parts of the main window (defined once in MainWindow.axaml, with all their logic in MainWindow).
/// A layout only arranges and frames them, so a new feature is written once and every layout shows it.
/// </summary>
public sealed record MainParts(
    Menu Menu,
    Control UpdBanner,
    Control NewButton,
    Control Quick,
    Control Actions,
    Control View,
    Control Sessions,
    Control Terminals,
    Control Commands,
    Control Status,
    Control Chips,
    MainActions Do);

/// <summary>Commands of the main window that a layout may put on its own buttons.</summary>
public sealed record MainActions(Action OpenFiles, Action KnownHosts, Action Appearance);

/// <summary>
/// One arrangement of the main window. Chosen in the settings and applied at start only: the terminals
/// live in a web view that reloads (and loses its screen) when it is moved to another parent.
/// </summary>
public abstract class MainLayout
{
    public abstract string Id { get; }

    /// <summary>Builds the window content from the parts. Called once, before the window is shown.</summary>
    public abstract Control Build(MainParts parts);

    /// <summary>The sessions are shown as cards (with filter chips) instead of plain tree rows.</summary>
    public virtual bool SessionCards => false;

    /// <summary>Width of the sessions panel (remembered between starts).</summary>
    public abstract double LeftWidth { get; set; }

    /// <summary>Width of the pinned commands panel (remembered between starts).</summary>
    public abstract double RightWidth { get; set; }

    public const string Classic = "classic";
    public const string Fluent = "fluent";
    public const string Compact = "compact";
    public const string Cards = "cards";

    /// <summary>The layouts in menu order.</summary>
    public static readonly string[] Ids = { Fluent, Cards, Compact, Classic };

    public static MainLayout Create(string? id) => Current = id switch
    {
        Fluent => new FluentLayout(),
        Compact => new CompactLayout(),
        Cards => new CardsLayout(),
        _ => new ClassicLayout()
    };

    /// <summary>The layout of the main window (dialogs follow its look).</summary>
    public static MainLayout? Current { get; private set; }

    /// <summary>Gives a dialog (any window but the main one) the layout's look. Classic: nothing.</summary>
    public virtual void StyleDialog(Window w) { }

    /// <summary>The layout's background color and rounded controls in a dialog.</summary>
    protected static void DialogLook(Window w, double radius)
    {
        Res(w, TemplatedControl.BackgroundProperty, "Horton.Ground");
        foreach (var style in new Style[]
                 {
                     new(x => x.OfType<Button>()), new(x => x.OfType<ToggleButton>()), new(x => x.OfType<TextBox>()),
                     new(x => x.OfType<ComboBox>()), new(x => x.OfType<NumericUpDown>())
                 })
        {
            style.Setters.Add(new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(radius)));
            w.Styles.Add(style);
        }
        SmallTabs(w);
    }

    /// <summary>Normal-sized tab headers (the Fluent theme's default is a large, 24 px heading style).</summary>
    protected static void SmallTabs(Control root, double fontSize = 14)
    {
        root.Styles.Add(new Style(x => x.OfType<TabItem>())
        {
            Setters =
            {
                new Setter(TemplatedControl.FontSizeProperty, fontSize),
                new Setter(Layoutable.MinHeightProperty, 34.0),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(12, 4))
            }
        });
    }

    /// <summary>Binds a property to a theme resource (follows light / dark mode).</summary>
    protected static void Res(Control c, AvaloniaProperty property, string key) =>
        c.Bind(property, c.GetResourceObservable(key));

    /// <summary>
    /// The layouts' own colors, one set per theme variant. Resource keys start with "Horton.".
    /// </summary>
    protected static void AddColors(Dictionary<string, (string Light, string Dark)> colors)
    {
        var res = Application.Current!.Resources;
        foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            if (!res.ThemeDictionaries.TryGetValue(variant, out var provider) || provider is not ResourceDictionary dict)
            {
                dict = new ResourceDictionary();
                res.ThemeDictionaries[variant] = dict;
            }
            foreach (var (key, v) in colors)
                dict[key] = new SolidColorBrush(Color.Parse(variant == ThemeVariant.Dark ? v.Dark : v.Light));
        }
    }

    protected static void DockTo(Control c, Avalonia.Controls.Dock dock) => DockPanel.SetDock(c, dock);

    protected static void Cell(Control c, int column, int row = 0)
    {
        Grid.SetColumn(c, column);
        Grid.SetRow(c, row);
    }
}

/// <summary>The layout of version 0.3: menu, toolbar, sessions left, terminals in the middle, commands right.</summary>
public sealed class ClassicLayout : MainLayout
{
    Grid? _grid;

    public override string Id => Classic;

    public override Control Build(MainParts p)
    {
        var root = new DockPanel();

        DockTo(p.Menu, Avalonia.Controls.Dock.Top);
        root.Children.Add(p.Menu);
        DockTo(p.UpdBanner, Avalonia.Controls.Dock.Top);
        root.Children.Add(p.UpdBanner);

        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        left.Children.Add(p.NewButton);
        left.Children.Add(p.Quick);
        left.Children.Add(p.Actions);
        DockTo(left, Avalonia.Controls.Dock.Left);
        DockTo(p.View, Avalonia.Controls.Dock.Right);
        var bar = new DockPanel { LastChildFill = false };
        bar.Children.Add(left);
        bar.Children.Add(p.View);
        var toolbar = new Border
        {
            BorderBrush = new SolidColorBrush(Color.Parse("#40808080")),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(6, 4),
            Child = bar
        };
        DockTo(toolbar, Avalonia.Controls.Dock.Top);
        root.Children.Add(toolbar);

        _grid = new Grid { ColumnDefinitions = new ColumnDefinitions("230,5,*,5,300") };
        p.Sessions.Margin = new Thickness(6, 6, 0, 6);
        p.Terminals.Margin = new Thickness(0, 6, 6, 6);
        p.Commands.Margin = new Thickness(0, 6, 6, 6);
        var split1 = new GridSplitter { Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns };
        var split2 = new GridSplitter { Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns };
        Cell(p.Sessions, 0);
        Cell(split1, 1);
        Cell(p.Terminals, 2);
        Cell(split2, 3);
        Cell(p.Commands, 4);
        _grid.Children.Add(p.Sessions);
        _grid.Children.Add(split1);
        _grid.Children.Add(p.Terminals);
        _grid.Children.Add(split2);
        _grid.Children.Add(p.Commands);
        root.Children.Add(_grid);
        return root;
    }

    public override double LeftWidth
    {
        get => _grid?.ColumnDefinitions[0].ActualWidth ?? 230;
        set { if (_grid != null) _grid.ColumnDefinitions[0].Width = new GridLength(value); }
    }

    public override double RightWidth
    {
        get => _grid?.ColumnDefinitions[4].ActualWidth ?? 300;
        set { if (_grid != null) _grid.ColumnDefinitions[4].Width = new GridLength(value); }
    }
}

/// <summary>
/// Windows 11 style: one top bar (menu, quick connect in the middle, actions), the panels as
/// rounded cards on a darker ground, "+ New" in the sessions card.
/// </summary>
public sealed class FluentLayout : MainLayout
{
    Grid? _grid;

    public override string Id => Fluent;

    public override void StyleDialog(Window w) => DialogLook(w, 6);

    public override Control Build(MainParts p)
    {
        AddColors(new()
        {
            ["Horton.Ground"] = ("#E6E9ED", "#16181C"),
            ["Horton.Card"] = ("#F8F9FA", "#23272D"),
            ["Horton.CardBorder"] = ("#D5DAE0", "#2E333A"),
        });

        var root = new DockPanel();
        Res(root, Panel.BackgroundProperty, "Horton.Ground");
        SmallTabs(root);

        // Top bar: menu left, quick connect centered, actions and view buttons right.
        p.Menu.Background = Brushes.Transparent;
        p.Menu.VerticalAlignment = VerticalAlignment.Center;
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        p.Actions.Margin = new Thickness(0);
        right.Children.Add(p.Actions);
        right.Children.Add(p.View);
        p.Quick.HorizontalAlignment = HorizontalAlignment.Center;
        p.Quick.VerticalAlignment = VerticalAlignment.Center;
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(6, 4, 8, 2) };
        Cell(p.Menu, 0);
        Cell(p.Quick, 1);
        Cell(right, 2);
        top.Children.Add(p.Menu);
        top.Children.Add(p.Quick);
        top.Children.Add(right);
        DockTo(top, Avalonia.Controls.Dock.Top);
        root.Children.Add(top);

        p.UpdBanner.Margin = new Thickness(8, 4, 8, 0);
        DockTo(p.UpdBanner, Avalonia.Controls.Dock.Top);
        root.Children.Add(p.UpdBanner);

        // "+ New" on top of the sessions card, in the accent color.
        p.NewButton.Classes.Add("accent");
        p.NewButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        p.NewButton.Margin = new Thickness(0, 0, 0, 10);
        if (p.NewButton is Button nb) nb.HorizontalContentAlignment = HorizontalAlignment.Center;
        var sessions = new DockPanel();
        DockTo(p.NewButton, Avalonia.Controls.Dock.Top);
        sessions.Children.Add(p.NewButton);
        sessions.Children.Add(p.Sessions);

        _grid = new Grid { ColumnDefinitions = new ColumnDefinitions("240,8,*,8,300"), Margin = new Thickness(8) };
        var c1 = Card(sessions, new Thickness(12));
        var c2 = Card(p.Terminals, new Thickness(6));
        var c3 = Card(p.Commands, new Thickness(12));
        var split1 = new GridSplitter { Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns };
        var split2 = new GridSplitter { Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns };
        Cell(c1, 0);
        Cell(split1, 1);
        Cell(c2, 2);
        Cell(split2, 3);
        Cell(c3, 4);
        _grid.Children.Add(c1);
        _grid.Children.Add(split1);
        _grid.Children.Add(c2);
        _grid.Children.Add(split2);
        _grid.Children.Add(c3);
        root.Children.Add(_grid);
        return root;
    }

    static Border Card(Control content, Thickness padding)
    {
        content.Margin = new Thickness(0);
        var b = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = padding, Child = content };
        Res(b, Border.BackgroundProperty, "Horton.Card");
        Res(b, Border.BorderBrushProperty, "Horton.CardBorder");
        return b;
    }

    public override double LeftWidth
    {
        get => _grid?.ColumnDefinitions[0].ActualWidth ?? 240;
        set { if (_grid != null) _grid.ColumnDefinitions[0].Width = new GridLength(value); }
    }

    public override double RightWidth
    {
        get => _grid?.ColumnDefinitions[4].ActualWidth ?? 300;
        set { if (_grid != null) _grid.ColumnDefinitions[4].Width = new GridLength(value); }
    }
}

/// <summary>
/// IDE style (VS Code-like), dense: an icon bar on the left, sessions above the pinned commands in
/// one side panel, the terminals taking the rest, and a status line in the accent color.
/// </summary>
public sealed class CompactLayout : MainLayout
{
    Grid? _grid;
    Grid? _side;
    double _right = 300;
    double _sideWidth = 250;

    public override string Id => Compact;

    public override void StyleDialog(Window w) => DialogLook(w, 3);

    public override Control Build(MainParts p)
    {
        AddColors(new()
        {
            ["Horton.Ground"] = ("#F3F4F6", "#181A1F"),
            ["Horton.Bar"] = ("#E4E7EB", "#121418"),
            ["Horton.Side"] = ("#ECEEF1", "#1B1E23"),
            ["Horton.Line"] = ("#D3D8DE", "#262A31"),
            ["Horton.Icon"] = ("#5A626C", "#8A909A"),
            ["Horton.Status"] = ("#3F6680", "#3F6680"),
        });
        // Dense controls everywhere (smaller paddings and row heights).
        if (Application.Current?.Styles.OfType<FluentTheme>().FirstOrDefault() is { } fluent)
            fluent.DensityStyle = DensityStyle.Compact;

        var root = new DockPanel();
        Res(root, Panel.BackgroundProperty, "Horton.Ground");
        SmallTabs(root, 12.5);

        // Top: menu, "+ New", quick connect in the middle, actions right.
        p.Menu.Background = Brushes.Transparent;
        p.Menu.VerticalAlignment = VerticalAlignment.Center;
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(p.Menu);
        left.Children.Add(p.NewButton);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        p.Actions.Margin = new Thickness(0);
        right.Children.Add(p.Actions);
        right.Children.Add(p.View);
        p.Quick.HorizontalAlignment = HorizontalAlignment.Center;
        p.Quick.VerticalAlignment = VerticalAlignment.Center;
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        Cell(left, 0);
        Cell(p.Quick, 1);
        Cell(right, 2);
        top.Children.Add(left);
        top.Children.Add(p.Quick);
        top.Children.Add(right);
        var topBar = new Border { Padding = new Thickness(4, 2, 6, 2), BorderThickness = new Thickness(0, 0, 0, 1), Child = top };
        Res(topBar, Border.BackgroundProperty, "Horton.Bar");
        Res(topBar, Border.BorderBrushProperty, "Horton.Line");
        DockTo(topBar, Avalonia.Controls.Dock.Top);
        root.Children.Add(topBar);

        DockTo(p.UpdBanner, Avalonia.Controls.Dock.Top);
        root.Children.Add(p.UpdBanner);

        // Bottom: the status line in the accent color.
        Res(p.Status, Border.BackgroundProperty, "Horton.Status");
        if (p.Status is Border sb && sb.Child is DockPanel sd)
            foreach (var tb in sd.Children.OfType<TextBlock>()) tb.Foreground = Brushes.White;
        DockTo(p.Status, Avalonia.Controls.Dock.Bottom);
        root.Children.Add(p.Status);

        // Side: sessions above the pinned commands, with a splitter between them.
        _side = new Grid { RowDefinitions = new RowDefinitions("3*,5,2*") };
        p.Sessions.Margin = new Thickness(6, 6, 6, 2);
        p.Commands.Margin = new Thickness(6, 2, 6, 6);
        var hsplit = new GridSplitter { Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Rows };
        Cell(p.Sessions, 0, 0);
        Cell(hsplit, 0, 1);
        Cell(p.Commands, 0, 2);
        _side.Children.Add(p.Sessions);
        _side.Children.Add(hsplit);
        _side.Children.Add(p.Commands);
        var sideBox = new Border { BorderThickness = new Thickness(0, 0, 1, 0), Child = _side };
        Res(sideBox, Border.BackgroundProperty, "Horton.Side");
        Res(sideBox, Border.BorderBrushProperty, "Horton.Line");

        // Icon bar: show / hide the side panel parts, files, known hosts.
        var bar = new StackPanel { Width = 44, Spacing = 2, Margin = new Thickness(0, 6, 0, 0) };
        bar.Children.Add(IconButton("M3,4 H21 V10 H3 Z M3,14 H21 V20 H3 Z", "Pane_Sessions", () => ToggleRow(0)));
        bar.Children.Add(IconButton("M4,6 L10,12 L4,18 L5.5,19.5 L13,12 L5.5,4.5 Z M12,18 H20 V20 H12 Z", "Pane_Commands", () => ToggleRow(2)));
        bar.Children.Add(IconButton("M3,6 H9 L11,8 H21 V19 H3 Z", "Tb_Files", p.Do.OpenFiles));
        bar.Children.Add(IconButton("M12,2 L20,5 V11 C20,16 16.5,20 12,22 C7.5,20 4,16 4,11 V5 Z", "Tb_KnownHosts", p.Do.KnownHosts));
        var barBox = new Border { BorderThickness = new Thickness(0, 0, 1, 0), Child = bar };
        Res(barBox, Border.BackgroundProperty, "Horton.Bar");
        Res(barBox, Border.BorderBrushProperty, "Horton.Line");
        DockTo(barBox, Avalonia.Controls.Dock.Left);
        root.Children.Add(barBox);

        _grid = new Grid { ColumnDefinitions = new ColumnDefinitions("250,4,*") };
        p.Terminals.Margin = new Thickness(0, 4, 4, 0);
        var vsplit = new GridSplitter { Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns };
        Cell(sideBox, 0);
        Cell(vsplit, 1);
        Cell(p.Terminals, 2);
        _grid.Children.Add(sideBox);
        _grid.Children.Add(vsplit);
        _grid.Children.Add(p.Terminals);
        root.Children.Add(_grid);
        return root;
    }

    Button IconButton(string path, string tipKey, Action click)
    {
        var icon = new PathIcon { Data = Geometry.Parse(path), Width = 18, Height = 18 };
        Res(icon, PathIcon.ForegroundProperty, "Horton.Icon");
        var b = new Button
        {
            Width = 40, Height = 40, Padding = new Thickness(0), Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Content = icon
        };
        Res(b, ToolTip.TipProperty, tipKey);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Hides or shows the sessions (row 0) or the commands (row 2); both hidden = no side panel.</summary>
    void ToggleRow(int row)
    {
        if (_side == null || _grid == null) return;
        var child = _side.Children.FirstOrDefault(c => Grid.GetRow(c) == row);
        if (child == null) return;
        child.IsVisible = !child.IsVisible;
        _side.RowDefinitions[row].Height = child.IsVisible ? new GridLength(row == 0 ? 3 : 2, GridUnitType.Star) : new GridLength(0);
        bool any = _side.Children.Any(c => Grid.GetRow(c) != 1 && c.IsVisible);
        var col = _grid.ColumnDefinitions[0];
        if (!any) { _sideWidth = col.ActualWidth; col.Width = new GridLength(0); }
        else if (col.ActualWidth < 1) col.Width = new GridLength(_sideWidth);
    }

    public override double LeftWidth
    {
        get => _grid != null && _grid.ColumnDefinitions[0].ActualWidth >= 1 ? _grid.ColumnDefinitions[0].ActualWidth : _sideWidth;
        set { _sideWidth = value; if (_grid != null) _grid.ColumnDefinitions[0].Width = new GridLength(value); }
    }

    /// <summary>No right panel here: the value of the other layouts is kept as it is.</summary>
    public override double RightWidth
    {
        get => _right;
        set => _right = value;
    }
}

/// <summary>
/// Airy, card based (Termius-like): a dark icon rail on the left, the sessions as cards with filter
/// chips, the terminals and the pinned commands as large rounded cards.
/// </summary>
public sealed class CardsLayout : MainLayout
{
    Grid? _grid;
    Control? _commandsCard;
    double _leftWidth = 330, _rightWidth = 280;

    public override string Id => Cards;

    public override void StyleDialog(Window w) => DialogLook(w, 10);
    public override bool SessionCards => true;

    public override Control Build(MainParts p)
    {
        AddColors(new()
        {
            ["Horton.Ground"] = ("#EEF1F4", "#14181D"),
            ["Horton.Side"] = ("#F7F9FB", "#1A1F25"),
            ["Horton.Card"] = ("#FFFFFF", "#222830"),
            ["Horton.CardBorder"] = ("#DCE2E8", "#2E3640"),
            ["Horton.Line"] = ("#DCE2E8", "#262C34"),
            ["Horton.Rail"] = ("#17212B", "#0F151B"),
            ["Horton.RailIcon"] = ("#9FB0C0", "#8796A5"),
            ["Horton.Avatar"] = ("#E3ECF3", "#2B3A47"),
            ["Horton.AvatarText"] = ("#2C4A5E", "#B9D3E3"),
            ["Horton.Muted"] = ("#5B6673", "#93A0AD"),
        });

        var root = new DockPanel();
        Res(root, Panel.BackgroundProperty, "Horton.Ground");
        SmallTabs(root);
        // The selected session: a ring around its card instead of a colored row behind it.
        root.Resources["TreeViewItemBackgroundSelected"] = Brushes.Transparent;
        root.Resources["TreeViewItemBackgroundSelectedPointerOver"] = Brushes.Transparent;
        // Cards fill the width of the column (no sideways scrolling; long text is cut with "…").
        root.Styles.Add(new Style(x => x.OfType<TreeView>())
        {
            Setters = { new Setter(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled) }
        });
        root.Styles.Add(new Style(x => x.OfType<Border>().Class("hcard").Class("sel"))
        {
            Setters = { new Setter(Border.BoxShadowProperty, BoxShadows.Parse("0 0 0 2 #5B8DB0")) }
        });

        // Left: the dark icon rail.
        var logo = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 4, 0, 14) };
        logo.Background = new SolidColorBrush(Color.Parse("#3F6680"));
        var railTop = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        railTop.Children.Add(logo);
        railTop.Children.Add(RailButton("M3,4 H21 V10 H3 Z M3,14 H21 V20 H3 Z", "Pane_Sessions", () => ToggleColumn(0)));
        railTop.Children.Add(RailButton("M4,6 L10,12 L4,18 L5.5,19.5 L13,12 L5.5,4.5 Z M12,18 H20 V20 H12 Z", "Pane_Commands", ToggleCommands));
        railTop.Children.Add(RailButton("M3,6 H9 L11,8 H21 V19 H3 Z", "Tb_Files", p.Do.OpenFiles));
        railTop.Children.Add(RailButton("M12,2 L20,5 V11 C20,16 16.5,20 12,22 C7.5,20 4,16 4,11 V5 Z", "Tb_KnownHosts", p.Do.KnownHosts));
        var appearance = RailButton("M12,3 A9,9 0 1 0 12,21 C13,21 13.5,20 13,19 C12.5,18 13,17 14,17 H16 A5,5 0 0 0 21,12 C21,7 17,3 12,3 Z", "Tb_Appearance", p.Do.Appearance);
        var rail = new DockPanel { Width = 64, Margin = new Thickness(0, 12) };
        DockTo(appearance, Avalonia.Controls.Dock.Bottom);
        rail.Children.Add(appearance);
        rail.Children.Add(railTop);
        var railBox = new Border { Child = rail };
        Res(railBox, Border.BackgroundProperty, "Horton.Rail");
        DockTo(railBox, Avalonia.Controls.Dock.Left);
        root.Children.Add(railBox);

        // Top of the work area: menu, quick connect, actions.
        p.Menu.Background = Brushes.Transparent;
        p.Menu.VerticalAlignment = VerticalAlignment.Center;
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        p.Actions.Margin = new Thickness(0);
        right.Children.Add(p.Actions);
        right.Children.Add(p.View);
        p.Quick.HorizontalAlignment = HorizontalAlignment.Center;
        p.Quick.VerticalAlignment = VerticalAlignment.Center;
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(8, 6, 12, 6) };
        Cell(p.Menu, 0);
        Cell(p.Quick, 1);
        Cell(right, 2);
        top.Children.Add(p.Menu);
        top.Children.Add(p.Quick);
        top.Children.Add(right);
        DockTo(top, Avalonia.Controls.Dock.Top);
        root.Children.Add(top);

        p.UpdBanner.Margin = new Thickness(12, 0, 12, 6);
        DockTo(p.UpdBanner, Avalonia.Controls.Dock.Top);
        root.Children.Add(p.UpdBanner);

        // Sessions column: "+ New" in accent, then the part (title, search), the chips, the cards.
        p.NewButton.Classes.Add("accent");
        p.NewButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        p.NewButton.Margin = new Thickness(0, 0, 0, 12);
        if (p.NewButton is Button nb) { nb.HorizontalContentAlignment = HorizontalAlignment.Center; nb.CornerRadius = new CornerRadius(10); nb.Padding = new Thickness(12, 8); }
        if (p.Sessions is DockPanel sp)
        {
            DockTo(p.Chips, Avalonia.Controls.Dock.Top);
            sp.Children.Insert(Math.Min(2, sp.Children.Count), p.Chips);
        }
        var sessions = new DockPanel { Margin = new Thickness(16, 12, 16, 16) };
        DockTo(p.NewButton, Avalonia.Controls.Dock.Top);
        sessions.Children.Add(p.NewButton);
        p.Sessions.Margin = new Thickness(0);
        sessions.Children.Add(p.Sessions);
        var sessionsBox = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Margin = new Thickness(12, 0, 0, 12), Child = sessions };
        Res(sessionsBox, Border.BackgroundProperty, "Horton.Side");
        Res(sessionsBox, Border.BorderBrushProperty, "Horton.Line");

        // Terminals and commands as large rounded cards.
        var terms = BigCard(p.Terminals, new Thickness(8));
        _commandsCard = BigCard(p.Commands, new Thickness(14));

        _grid = new Grid { ColumnDefinitions = new ColumnDefinitions("340,10,*,10,280") };
        _grid.ColumnDefinitions[0].MinWidth = 280;
        var split1 = new GridSplitter { Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns };
        var split2 = new GridSplitter { Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns };
        terms.Margin = new Thickness(0, 0, 0, 12);
        _commandsCard.Margin = new Thickness(0, 0, 12, 12);
        Cell(sessionsBox, 0);
        Cell(split1, 1);
        Cell(terms, 2);
        Cell(split2, 3);
        Cell(_commandsCard, 4);
        _grid.Children.Add(sessionsBox);
        _grid.Children.Add(split1);
        _grid.Children.Add(terms);
        _grid.Children.Add(split2);
        _grid.Children.Add(_commandsCard);
        root.Children.Add(_grid);
        return root;
    }

    static Border BigCard(Control content, Thickness padding)
    {
        content.Margin = new Thickness(0);
        var b = new Border { CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), Padding = padding, Child = content };
        Res(b, Border.BackgroundProperty, "Horton.Card");
        Res(b, Border.BorderBrushProperty, "Horton.CardBorder");
        return b;
    }

    static Button RailButton(string path, string tipKey, Action click)
    {
        var icon = new PathIcon { Data = Geometry.Parse(path), Width = 20, Height = 20 };
        Res(icon, PathIcon.ForegroundProperty, "Horton.RailIcon");
        var b = new Button
        {
            Width = 46, Height = 46, Padding = new Thickness(0), Background = Brushes.Transparent, CornerRadius = new CornerRadius(12),
            HorizontalAlignment = HorizontalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Content = icon
        };
        Res(b, ToolTip.TipProperty, tipKey);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Shows / hides the sessions column (0).</summary>
    void ToggleColumn(int col)
    {
        if (_grid == null) return;
        var cd = _grid.ColumnDefinitions[col];
        if (cd.ActualWidth >= 1) { _leftWidth = cd.ActualWidth; cd.MinWidth = 0; cd.Width = new GridLength(0); }
        else { cd.Width = new GridLength(_leftWidth); cd.MinWidth = 280; }
        foreach (var c in _grid.Children.Where(c => Grid.GetColumn(c) == col)) c.IsVisible = cd.Width.Value > 0;
    }

    void ToggleCommands()
    {
        if (_grid == null || _commandsCard == null) return;
        var cd = _grid.ColumnDefinitions[4];
        if (_commandsCard.IsVisible) { _rightWidth = cd.ActualWidth; cd.Width = new GridLength(0); _commandsCard.IsVisible = false; }
        else { cd.Width = new GridLength(_rightWidth); _commandsCard.IsVisible = true; }
    }

    public override double LeftWidth
    {
        get => _grid != null && _grid.ColumnDefinitions[0].ActualWidth >= 1 ? _grid.ColumnDefinitions[0].ActualWidth : _leftWidth;
        set { _leftWidth = Math.Max(value, 320); if (_grid != null) _grid.ColumnDefinitions[0].Width = new GridLength(_leftWidth); }
    }

    public override double RightWidth
    {
        get => _grid != null && _grid.ColumnDefinitions[4].ActualWidth >= 1 ? _grid.ColumnDefinitions[4].ActualWidth : _rightWidth;
        set { _rightWidth = value; if (_grid != null) _grid.ColumnDefinitions[4].Width = new GridLength(value); }
    }
}
