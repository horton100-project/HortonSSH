using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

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

    public static MainLayout Create(string? id) => id switch
    {
        _ => new ClassicLayout()
    };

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
