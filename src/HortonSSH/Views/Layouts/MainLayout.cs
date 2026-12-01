using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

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
    Control Commands);

/// <summary>
/// One arrangement of the main window. Chosen in the settings and applied at start only: the terminals
/// live in a web view that reloads (and loses its screen) when it is moved to another parent.
/// </summary>
public abstract class MainLayout
{
    public abstract string Id { get; }

    /// <summary>Builds the window content from the parts. Called once, before the window is shown.</summary>
    public abstract Control Build(MainParts parts);

    /// <summary>Width of the sessions panel (remembered between starts).</summary>
    public abstract double LeftWidth { get; set; }

    /// <summary>Width of the pinned commands panel (remembered between starts).</summary>
    public abstract double RightWidth { get; set; }

    public const string Classic = "classic";
    public const string Fluent = "fluent";

    /// <summary>The layouts in menu order.</summary>
    public static readonly string[] Ids = { Fluent, Classic };

    public static MainLayout Create(string? id) => id switch
    {
        Fluent => new FluentLayout(),
        _ => new ClassicLayout()
    };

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
