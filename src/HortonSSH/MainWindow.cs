using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using HortonSSH.Models;
using HortonSSH.Services;
using HortonSSH.Terminal;

namespace HortonSSH.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        var st = AppData.Settings;
        Width = st.WindowWidth;
        Height = st.WindowHeight;
        if (st.WindowMaximized) WindowState = WindowState.Maximized;
        MainGrid.ColumnDefinitions[0].Width = new GridLength(Math.Clamp(st.LeftPanelWidth, 120, 800));

        UpdateTitle();
        BuildThemeMenu();
        BuildLangMenu();
        QuickBox.ItemsSource = st.QuickHistory.ToList();
        RefreshSessions();

        Loc.Changed += () =>
        {
            UpdateTitle();
            BuildThemeMenu();
            BuildLangMenu();
            RefreshSessions(); // Favorites / Recent are texts too
        };
        AppTheme.Changed += BuildThemeMenu;

        SessionFilter.TextChanged += (_, _) => RefreshSessions();
        SessionTree.DoubleTapped += SessionTree_DoubleTapped;
        SessionTree.KeyDown += SessionTree_KeyDown;
        // Right click selects the item under the mouse, so the menu acts on it.
        SessionTree.AddHandler(PointerPressedEvent, SessionTree_PointerPressed, RoutingStrategies.Tunnel);
        SessionMenu.Opening += (_, _) => UpdateSessionMenu();
        QuickBox.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; DoQuickConnect(); }
        }, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, Window_KeyDown, RoutingStrategies.Tunnel);

        Closing += MainWindow_Closing;
    }

    void UpdateTitle()
    {
        var v = Updater.Current;
        Title = $"{AppInfo.Name} {v.Major}.{v.Minor}.{v.Build} – {Loc.T("Pv_Suffix")}";
    }

    // ================= Sessions (left) =================

    void RefreshSessions()
    {
        var filter = (SessionFilter.Text ?? "").Trim();
        var collapsed = SessionTree.Items.OfType<TreeViewItem>()
            .Where(i => !i.IsExpanded).Select(i => i.Tag as string).ToHashSet();
        SessionTree.Items.Clear();

        TreeViewItem MakeItem(SessionEntry s)
        {
            var item = new TreeViewItem { Header = SessionHeader(s), Tag = s };
            ToolTip.SetTip(item, s.Address + JumpTip(s)
                                 + string.Concat(s.Tunnels.Select(t => "\n⇄ " + t))
                                 + (s.Notes != null ? "\n" + s.Notes : ""));
            return item;
        }

        TreeViewItem MakeGroup(string tag, string title, bool expanded) => new()
        {
            Header = new TextBlock { Text = title, FontWeight = FontWeight.SemiBold },
            Tag = tag,
            IsExpanded = expanded
        };

        // Shortcut groups on top (not while filtering, to avoid double hits)
        void AddShortcutGroup(string tag, string title, IEnumerable<SessionEntry> items)
        {
            var l = items.ToList();
            if (l.Count == 0) return;
            var gi = MakeGroup(tag, title, !collapsed.Contains(tag));
            foreach (var s in l) gi.Items.Add(MakeItem(s));
            SessionTree.Items.Add(gi);
        }
        if (filter.Length == 0)
        {
            AddShortcutGroup("\u0001fav", "⭐ " + Loc.T("Pane_Favorites"),
                AppData.Sessions.Where(s => s.Favorite).OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase));
            AddShortcutGroup("\u0001recent", "🕘 " + Loc.T("Pane_Recent"),
                AppData.Sessions.Where(s => s.LastUsed != null).OrderByDescending(s => s.LastUsed).Take(5));
        }

        var list = AppData.Sessions
            .Where(s => filter.Length == 0
                        || s.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                        || s.Host.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                        || s.ComPort.Contains(filter, StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase);

        foreach (var g in list.GroupBy(s => s.Group).OrderBy(g => g.Key.Length == 0).ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            if (g.Key.Length > 0)
            {
                var gi = MakeGroup(g.Key, "📁 " + g.Key, filter.Length > 0 || !collapsed.Contains(g.Key));
                foreach (var s in g) gi.Items.Add(MakeItem(s));
                SessionTree.Items.Add(gi);
            }
            else
                foreach (var s in g) SessionTree.Items.Add(MakeItem(s));
        }
    }

    static Control SessionHeader(SessionEntry s)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        if (TabColors.Brush(s.TabColor) is { } b)
            sp.Children.Add(new Border
            {
                Width = 4, Height = 14, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 5, 0),
                Background = b, VerticalAlignment = VerticalAlignment.Center
            });
        sp.Children.Add(new TextBlock { Text = (s.IsSerial ? "🔌 " : "🖥 ") + s.Name });
        return sp;
    }

    static string JumpTip(SessionEntry s)
    {
        if (s.JumpSessionId is not Guid id) return "";
        var j = AppData.Sessions.FirstOrDefault(x => x.Id == id);
        return "\n" + Loc.T("Jump_Tip", j?.Name ?? "?");
    }

    SessionEntry? SelectedSession => (SessionTree.SelectedItem as TreeViewItem)?.Tag as SessionEntry;

    static TreeViewItem? ItemOf(object? source) =>
        (source as Visual)?.FindAncestorOfType<TreeViewItem>(includeSelf: true);

    void SessionTree_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(SessionTree).Properties.IsRightButtonPressed && ItemOf(e.Source) is { } item)
            SessionTree.SelectedItem = item;
    }

    void SessionTree_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (ItemOf(e.Source)?.Tag is SessionEntry s)
        {
            e.Handled = true;
            OpenTab(s);
        }
    }

    void SessionTree_KeyDown(object? sender, KeyEventArgs e)
    {
        if (SelectedSession is not { } s) return;
        if (e.Key == Key.Enter) { e.Handled = true; OpenTab(s); }
        else if (e.Key == Key.Delete) { e.Handled = true; _ = DeleteSession(s); }
        else if (e.Key == Key.F2) { e.Handled = true; _ = EditSession(s); }
    }

    void UpdateSessionMenu()
    {
        bool has = SelectedSession != null;
        MiConnect.IsEnabled = MiFavorite.IsEnabled = MiEdit.IsEnabled = MiDuplicate.IsEnabled = MiDelete.IsEnabled = has;
        MiFavorite.IsChecked = SelectedSession?.Favorite == true;
    }

    void SessionConnect_Click(object? sender, RoutedEventArgs e) { if (SelectedSession is { } s) OpenTab(s); }

    void SessionFavorite_Click(object? sender, RoutedEventArgs e)
    {
        if (SelectedSession is not { } s) return;
        s.Favorite = !s.Favorite;
        AppData.SaveSessions();
        RefreshSessions();
    }

    async void NewSession_Click(object? sender, RoutedEventArgs e)
    {
        var entry = new SessionEntry();
        if (SessionTree.SelectedItem is TreeViewItem { Tag: string g } && !g.StartsWith('\u0001')) entry.Group = g;
        else if (SelectedSession is { } cur) entry.Group = cur.Group;

        var r = await SessionDialog.Ask(this, entry);
        if (r == null) return;
        AppData.Sessions.Add(r);
        AppData.SaveSessions();
        RefreshSessions();
    }

    void SessionEdit_Click(object? sender, RoutedEventArgs e) { if (SelectedSession is { } s) _ = EditSession(s); }

    async Task EditSession(SessionEntry s)
    {
        var r = await SessionDialog.Ask(this, s);
        if (r == null) return;
        var i = AppData.Sessions.FindIndex(x => x.Id == s.Id);
        if (i >= 0) AppData.Sessions[i] = r;
        AppData.SaveSessions();
        RefreshSessions();
    }

    async void SessionDuplicate_Click(object? sender, RoutedEventArgs e)
    {
        if (SelectedSession is not { } s) return;
        var copy = s.Clone();
        copy.Id = Guid.NewGuid();
        copy.LastUsed = null;
        copy.Favorite = false;
        copy.Name = s.Name + " " + Loc.T("Copy_Suffix");
        var r = await SessionDialog.Ask(this, copy);
        if (r == null) return;
        AppData.Sessions.Add(r);
        AppData.SaveSessions();
        RefreshSessions();
    }

    void SessionDelete_Click(object? sender, RoutedEventArgs e) { if (SelectedSession is { } s) _ = DeleteSession(s); }

    async Task DeleteSession(SessionEntry s)
    {
        if (!await Dialogs.Confirm(AppInfo.Name, Loc.T("Confirm_DeleteSession", s.Name), warning: true, owner: this)) return;
        AppData.Sessions.RemoveAll(x => x.Id == s.Id);
        AppData.SaveSessions();
        RefreshSessions();
    }

    // ================= Quick connect =================

    void QuickFocus_Click(object? sender, RoutedEventArgs e) => QuickBox.Focus();

    void QuickConnect_Click(object? sender, RoutedEventArgs e) => DoQuickConnect();

    void DoQuickConnect()
    {
        var text = (QuickBox.Text ?? "").Trim();
        if (text.Length == 0) { QuickBox.Focus(); return; }
        var s = QuickConnect.Parse(text);
        if (s == null)
        {
            _ = Dialogs.Message(AppInfo.Name, Loc.T("Quick_Bad", text), this);
            return;
        }

        var hist = AppData.Settings.QuickHistory;
        hist.RemoveAll(h => h.Equals(text, StringComparison.OrdinalIgnoreCase));
        hist.Insert(0, text);
        if (hist.Count > 10) hist.RemoveRange(10, hist.Count - 10);
        AppData.SaveSettings();
        QuickBox.ItemsSource = hist.ToList();
        QuickBox.Text = "";

        OpenTab(s); // temporary session: not in the saved list
    }

    // ================= Tabs =================

    void OpenTab(SessionEntry s)
    {
        if (s.IsSerial)
        {
            _ = Dialogs.Message(AppInfo.Name, Loc.T("Pv_NotYet"), this);
            return;
        }
        if (AppData.Sessions.Any(x => x.Id == s.Id))
        {
            s.LastUsed = DateTime.Now;
            AppData.SaveSessions();
            RefreshSessions();
        }

        var term = new TerminalTab(s, this);
        var close = new Button
        {
            Content = "✕", Padding = new Thickness(5, 0), Margin = new Thickness(8, 0, 0, 0), FontSize = 11,
            Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center
        };
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        if (TabColors.Brush(s.TabColor) is { } b)
            header.Children.Add(new Border { Width = 4, Height = 14, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 6, 0), Background = b, VerticalAlignment = VerticalAlignment.Center });
        header.Children.Add(new TextBlock { Text = s.Name, VerticalAlignment = VerticalAlignment.Center });
        header.Children.Add(close);

        var tab = new TabItem { Header = header, Content = term };
        close.Click += (_, _) => CloseTab(tab);
        Tabs.Items.Add(tab);
        Tabs.SelectedItem = tab;
        UpdateEmpty();
    }

    void CloseTab(TabItem tab)
    {
        (tab.Content as TerminalTab)?.Dispose();
        Tabs.Items.Remove(tab);
        UpdateEmpty();
    }

    void UpdateEmpty()
    {
        bool any = Tabs.Items.Count > 0;
        Tabs.IsVisible = any;
        EmptyHint.IsVisible = !any;
    }

    // ================= Menus =================

    void BuildThemeMenu()
    {
        var items = new List<MenuItem>();
        foreach (var m in AppTheme.Modes)
        {
            var mode = m;
            var mi = new MenuItem { Header = Loc.T("Theme_" + m), ToggleType = MenuItemToggleType.Radio, IsChecked = m == AppTheme.Current };
            mi.Click += (_, _) =>
            {
                AppTheme.Apply(mode);
                AppData.Settings.Theme = mode;
                AppData.SaveSettings();
            };
            items.Add(mi);
        }
        MiTheme.ItemsSource = items;
    }

    void BuildLangMenu()
    {
        var items = new List<MenuItem>();
        foreach (var (code, name) in Loc.Languages)
        {
            var c = code;
            var mi = new MenuItem { Header = name, ToggleType = MenuItemToggleType.Radio, IsChecked = code == Loc.Current };
            mi.Click += (_, _) =>
            {
                AppData.Settings.Language = c;
                AppData.SaveSettings();
                if (BuiltInCommands.Relocalize(AppData.Commands)) AppData.SaveCommands();
                Loc.Apply(c);
            };
            items.Add(mi);
        }
        MiLang.ItemsSource = items;
    }

    void About_Click(object? sender, RoutedEventArgs e) =>
        _ = Dialogs.Message(Loc.T("Tb_About"), Title + "\n\n" + Loc.T("About_Text"), this);

    void Exit_Click(object? sender, RoutedEventArgs e) => Close();

    void Window_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != (KeyModifiers.Control | KeyModifiers.Shift)) return;
        if (e.Key == Key.N) { e.Handled = true; NewSession_Click(this, new RoutedEventArgs()); }
        else if (e.Key == Key.T) { e.Handled = true; QuickBox.Focus(); }
    }

    // ================= Window =================

    void MainWindow_Closing(object? sender, WindowClosingEventArgs e)
    {
        var st = AppData.Settings;
        st.WindowMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            st.WindowWidth = Width;
            st.WindowHeight = Height;
        }
        st.LeftPanelWidth = MainGrid.ColumnDefinitions[0].ActualWidth;
        try { AppData.SaveSettings(); } catch { }

        foreach (var t in Tabs.Items.OfType<TabItem>().Select(i => i.Content).OfType<TerminalTab>()) t.Dispose();
    }
}
