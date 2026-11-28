using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using SshDeck.Models;
using SshDeck.Services;

namespace HortonSSH;

/// <summary>Prototype main window: saved sessions on the left, terminal tabs in the middle.</summary>
public sealed class MainWindow : Window
{
    readonly TabControl _tabs = new();
    readonly ListBox _list = new();
    readonly TextBox _quick = new() { PlaceholderText = "felhasználó@gép:port", Width = 260 };

    public MainWindow()
    {
        var v = typeof(MainWindow).Assembly.GetName().Version;
        Title = $"Horton SSH {v?.Major}.{v?.Minor}.{v?.Build} – próbaverzió";
        Width = 1200;
        Height = 760;
        try { Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://HortonSSH/Assets/HortonSSH.ico"))); } catch { }

        // top: quick connect
        var go = new Button { Content = "Csatlakozás" };
        go.Click += (_, _) => QuickConnectNow();
        _quick.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; QuickConnectNow(); }
        }, RoutingStrategies.Tunnel);
        var top = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(8, 6),
            Children = { new TextBlock { Text = "⚡", VerticalAlignment = VerticalAlignment.Center }, _quick, go }
        };

        // left: saved sessions
        var caption = new TextBlock { Text = "Mentett kapcsolatok", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
        var left = new DockPanel { Width = 250, Margin = new Thickness(8, 0, 4, 8) };
        DockPanel.SetDock(caption, Dock.Top);
        left.Children.Add(caption);
        left.Children.Add(_list);
        _list.DoubleTapped += (_, _) =>
        {
            if (_list.SelectedItem is ListBoxItem { Tag: SessionEntry s }) Open(s);
        };

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(left, Dock.Left);
        root.Children.Add(top);
        root.Children.Add(left);
        root.Children.Add(_tabs);
        Content = root;

        _tabs.SelectionChanged += (_, _) => ((_tabs.SelectedItem as TabItem)?.Content as TerminalTab)?.FocusTerminal();
        Closing += (_, _) =>
        {
            foreach (var t in _tabs.Items.OfType<TabItem>().Select(i => i.Content).OfType<TerminalTab>()) t.Dispose();
        };

        LoadSessions();
    }

    void LoadSessions()
    {
        var sessions = Store.LoadList<SessionEntry>("sessions.json")
            .Where(s => !s.IsSerial)
            .OrderBy(s => s.Group, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        _list.Items.Clear();
        foreach (var s in sessions)
            _list.Items.Add(new ListBoxItem
            {
                Content = string.IsNullOrWhiteSpace(s.Group) ? s.Name : $"{s.Group} / {s.Name}",
                Tag = s
            });
        if (sessions.Count == 0)
            _list.Items.Add(new ListBoxItem
            {
                IsEnabled = false,
                Content = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Brushes.Gray,
                    Text = "Nincs mentett kapcsolat.\n\nA Windows-verzió sessions.json fájlját ide másolhatod:\n" + Store.DataDir +
                           "\n\nVagy használd fent a gyors csatlakozást."
                }
            });
    }

    void QuickConnectNow()
    {
        var text = _quick.Text?.Trim() ?? "";
        if (text.Length == 0) return;
        var s = QuickConnect.Parse(text);
        if (s == null)
        {
            _ = Dialogs.YesNo(this, "Gyors csatlakozás", $"Ezt nem értem: {text}\n\nPélda: root@192.168.1.10:22");
            return;
        }
        Open(s);
    }

    void Open(SessionEntry s)
    {
        var term = new TerminalTab(s, this);
        var close = new Button { Content = "✕", Padding = new Thickness(4, 0), Margin = new Thickness(8, 0, 0, 0), FontSize = 11 };
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { new TextBlock { Text = s.Name, VerticalAlignment = VerticalAlignment.Center }, close }
        };
        var tab = new TabItem { Header = header, Content = term };
        close.Click += (_, _) =>
        {
            term.Dispose();
            _tabs.Items.Remove(tab);
        };
        _tabs.Items.Add(tab);
        _tabs.SelectedItem = tab;
    }
}
