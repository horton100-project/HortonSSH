using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HortonSSH.Models;
using HortonSSH.Services;
using HortonSSH.Terminal;
using HortonSSH.Views.Layouts;

namespace HortonSSH.Views;

public partial class MainWindow : Window
{
    readonly MainLayout _layout;

    public MainWindow()
    {
        InitializeComponent();

        var st = AppData.Settings;
        // The chosen layout takes the parts out of PartsHost and arranges them (once, before anything runs in them).
        _layout = MainLayout.Create(st.Layout);
        var parts = new MainParts(MainMenu, UpdBanner, TbNewBtn, TbQuick, TbActions, TbView, SessionsPart, TermPart, CommandsPart,
            StatusPart, SessionChips,
            new MainActions(() => Files_Click(this, new RoutedEventArgs()), () => KnownHosts_Click(this, new RoutedEventArgs()),
                            () => Appearance_Click(this, new RoutedEventArgs())));
        PartsHost.Children.Clear();
        Content = _layout.Build(parts);

        Width = st.WindowWidth;
        Height = st.WindowHeight;
        if (st.WindowMaximized) WindowState = WindowState.Maximized;
        _layout.LeftWidth = Math.Clamp(st.LeftPanelWidth, 120, 800);
        _layout.RightWidth = Math.Clamp(st.RightPanelWidth, 120, 900);
        // The status line also shows things that change without an event (split, log): refresh it now and then.
        new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
        {
            if (StatusPart.Parent != null) UpdateStatus();
        }).Start();

        UpdateTitle();
        BuildThemeMenu();
        BuildLangMenu();
        BuildLayoutMenu();
        QuickBox.ItemsSource = st.QuickHistory.ToList();
        EnsureSessionOrder();
        HookSessionDrag();
        RefreshSessions();
        CmdOnlyActive.IsChecked = st.CommandsOnlyActive;
        RefreshCommands();
        CmdOnlyActive.IsCheckedChanged += (_, _) =>
        {
            AppData.Settings.CommandsOnlyActive = CmdOnlyActive.IsChecked == true;
            AppData.SaveSettings();
            RefreshCommands();
        };
        CommandFilter.TextChanged += (_, _) => RefreshCommands();
        CommandTree.AddHandler(PointerPressedEvent, CommandTree_PointerPressed, RoutingStrategies.Tunnel);
        CommandTree.AddHandler(PointerReleasedEvent, CommandTree_PointerReleased, RoutingStrategies.Tunnel);
        CommandMenu.Opening += (_, _) =>
        {
            bool has = SelectedCommand != null;
            MiCmdInsert.IsEnabled = MiCmdRun.IsEnabled = MiCmdCopy.IsEnabled = MiCmdEdit.IsEnabled = MiCmdDelete.IsEnabled = has;
        };

        Loc.Changed += () =>
        {
            UpdateTitle();
            BuildThemeMenu();
            BuildLangMenu();
            BuildLayoutMenu();
            RefreshSessions(); // Favorites / Recent are texts too
            RefreshCommands(); // built-in commands are translated
            UpdateBroadcastUi();
        };
        AppTheme.Changed += BuildThemeMenu;

        SessionFilter.TextChanged += (_, _) => RefreshSessions();
        SessionTree.DoubleTapped += SessionTree_DoubleTapped;
        SessionTree.SelectionChanged += (_, _) => MarkSelectedCard();
        SessionTree.LayoutUpdated += (_, _) => FitCards();
        SessionTree.KeyDown += SessionTree_KeyDown;
        // Right click selects the item under the mouse, so the menu acts on it.
        SessionTree.AddHandler(PointerPressedEvent, SessionTree_PointerPressed, RoutingStrategies.Tunnel);
        SessionMenu.Opening += (_, _) => UpdateSessionMenu();
        QuickBox.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; DoQuickConnect(); }
        }, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, Window_KeyDown, RoutingStrategies.Tunnel);
        MiTerminal.SubmenuOpened += (_, _) => UpdateTerminalMenu();
        Tabs.SelectionChanged += Tabs_SelectionChanged;

        Closing += MainWindow_Closing;
        MiImportPutty.IsVisible = OperatingSystem.IsWindows();
        BtnEmptyPutty.IsVisible = MiImportPutty.IsVisible;
        MiUpdAuto.IsChecked = st.UpdateCheck && st.UpdateCheckAsked;
        MiAutoKeys.IsChecked = st.AutoKeys;
        MiVncLog.IsChecked = st.VncDebugLog;
        MiPasteWarn.IsChecked = st.PasteWarnMultiLine;
        UpdateMenuGestures();
        Opened += async (_, _) =>
        {
            if (Backup.RestoreMessage is { } restored) await Dialogs.Message(AppInfo.Name, restored, this);
            if (!AppData.Settings.LayoutAsked && await AskLayoutFirstTime()) return; // restarting with the chosen layout
            if (!AppData.Settings.BackupFolderAsked) await AskBackupFolderFirstTime();
            if (!AppData.Settings.UpdateCheckAsked) await AskUpdateCheckFirstTime();
            if (!AppData.Settings.ImportOfferAsked) await OfferImportFirstTime();
            Backup.Startup();
            if (Updater.AutoCheckDue) await CheckUpdatesAsync(manual: false);
        };
        // The native web view can come back blank after switching windows: repaint the visible terminal.
        Activated += (_, _) => Dispatcher.UIThread.Post(() => ActiveTab?.Refresh(), DispatcherPriority.Background);
    }

    void UpdateTitle()
    {
        var v = Updater.Current;
        Title = $"{AppInfo.Name} {v.Major}.{v.Minor}.{v.Build}";
    }

    // ================= Sessions (left) =================

    /// <summary>Session filter chips (Cards layout): all | fav | ssh | serial.</summary>
    string _kindFilter = "all";

    void Chip_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: string kind }) _kindFilter = kind;
        foreach (var chip in new[] { ChipAll, ChipFav, ChipSsh, ChipSerial })
            chip.IsChecked = (string?)chip.Tag == _kindFilter;
        RefreshSessions();
    }

    bool KindMatches(SessionEntry s) => _kindFilter switch
    {
        "fav" => s.Favorite,
        "ssh" => !s.IsSerial && !s.IsVnc,
        "serial" => s.IsSerial,
        _ => true
    };

    /// <summary>A tab of this session is open and logged in (shown on the session cards).</summary>
    bool IsConnected(SessionEntry s) =>
        _views.Values.Any(v => v.Session.Id == s.Id && v.State == TabState.Connected);

    void RefreshSessions()
    {
        var filter = (SessionFilter.Text ?? "").Trim();
        var collapsed = _collapsedGroups; // remembered between starts (settings)
        var selectedId = SelectedSession?.Id;
        SessionTree.Items.Clear();
        SessionsEmpty.IsVisible = AppData.Sessions.Count == 0;
        TreeViewItem? reselect = null;

        TreeViewItem MakeItem(SessionEntry s)
        {
            var item = new TreeViewItem { Header = _layout.SessionCards ? SessionCard(s) : SessionHeader(s), Tag = s };
            if (s.Id == selectedId && reselect == null) reselect = item;
            ToolTip.SetTip(item, s.Address + JumpTip(s)
                                 + string.Concat(s.Tunnels.Select(t => "\n⇄ " + t))
                                 + (s.Notes != null ? "\n" + s.Notes : ""));
            return item;
        }

        TreeViewItem MakeGroup(string tag, string title, bool expanded)
        {
            var gi = new TreeViewItem
            {
                Header = new TextBlock { Text = title, FontWeight = FontWeight.SemiBold },
                Tag = tag,
                IsExpanded = expanded
            };
            // Opened / closed by the user: remembered (not while filtering – then every folder is open)
            gi.PropertyChanged += (_, e) =>
            {
                if (e.Property != TreeViewItem.IsExpandedProperty || (SessionFilter.Text ?? "").Trim().Length > 0) return;
                SetGroupCollapsed(tag, !gi.IsExpanded);
            };
            return gi;
        }

        // Shortcut groups on top (not while filtering, to avoid double hits)
        void AddShortcutGroup(string tag, string title, IEnumerable<SessionEntry> items)
        {
            var l = items.ToList();
            if (l.Count == 0) return;
            var gi = MakeGroup(tag, title, !collapsed.Contains(tag));
            foreach (var s in l) gi.Items.Add(MakeItem(s));
            SessionTree.Items.Add(gi);
        }
        if (filter.Length == 0 && _kindFilter == "all")
        {
            AddShortcutGroup("\u0001fav", "⭐ " + Loc.T("Pane_Favorites"),
                AppData.Sessions.Where(s => s.Favorite).OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase));
            AddShortcutGroup("\u0001recent", "🕘 " + Loc.T("Pane_Recent"),
                AppData.Sessions.Where(s => s.LastUsed != null).OrderByDescending(s => s.LastUsed).Take(5));
        }

        var list = AppData.Sessions
            .Where(KindMatches)
            .Where(s => filter.Length == 0
                        || s.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                        || s.Host.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                        || s.ComPort.Contains(filter, StringComparison.CurrentCultureIgnoreCase));

        // The user's own order (drag and drop): sessions as saved, folders as in SessionGroupOrder
        foreach (var g in list.GroupBy(s => s.Group).OrderBy(g => g.Key.Length == 0).ThenBy(g => GroupRank(g.Key))
                              .ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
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
        if (reselect != null) SessionTree.SelectedItem = reselect;
        MarkSelectedCard();
    }

    /// <summary>Cards layout: the selected session's card gets the "sel" class (a ring around it).</summary>
    void MarkSelectedCard()
    {
        if (!_layout.SessionCards) return;
        foreach (var item in AllItems(SessionTree.Items))
            if (item.Header is Border b && b.Classes.Contains("hcard"))
                b.Classes.Set("sel", ReferenceEquals(item, SessionTree.SelectedItem));
    }

    /// <summary>
    /// Cards layout: each card exactly as wide as the room left of it in the list, so long text is cut
    /// with "…" (the tree itself would give its rows unlimited width).
    /// </summary>
    void FitCards()
    {
        if (!_layout.SessionCards) return;
        var w = SessionTree.Bounds.Width;
        if (w < 1) return;
        foreach (var item in AllItems(SessionTree.Items))
        {
            if (item.Header is not Border b || !b.Classes.Contains("hcard") || !b.IsEffectivelyVisible) continue;
            if (b.TranslatePoint(new Point(0, 0), SessionTree) is not { } pt) continue;
            var target = Math.Max(120, w - pt.X - 18);
            if (double.IsNaN(b.Width) || Math.Abs(b.Width - target) > 0.5) b.Width = target;
        }
    }

    static IEnumerable<TreeViewItem> AllItems(System.Collections.IEnumerable items)
    {
        foreach (var i in items.OfType<TreeViewItem>())
        {
            yield return i;
            foreach (var c in AllItems(i.Items)) yield return c;
        }
    }

    static void Res(Control c, AvaloniaProperty property, string key) => c.Bind(property, c.GetResourceObservable(key));

    /// <summary>Session as a card (Cards layout): initial, name, address / jump host / tunnels, "connected" badge.</summary>
    Control SessionCard(SessionEntry s)
    {
        var initial = new TextBlock
        {
            Text = s.Name.Length > 0 ? s.Name[..1].ToUpperInvariant() : "?",
            FontWeight = FontWeight.Bold, FontSize = 15,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        // The chosen icon, or the first letter of the name.
        Control mark = initial;
        if (SessionIcons.Of(s, 18) is PathIcon pi) { pi.HorizontalAlignment = HorizontalAlignment.Center; mark = pi; }
        var avatar = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(9), Child = mark };
        if (TabColors.Brush(s.TabColor) is { } tc) { avatar.Background = tc; initial.Foreground = Brushes.White; if (mark is PathIcon p1) p1.Foreground = Brushes.White; }
        else
        {
            Res(avatar, Border.BackgroundProperty, "Horton.Avatar");
            Res(mark, mark is PathIcon ? PathIcon.ForegroundProperty : TextBlock.ForegroundProperty, "Horton.AvatarText");
        }

        var sub = new List<string> { s.IsSerial || s.IsVnc ? s.Address : (s.User.Length > 0 ? s.User + " · " : "") + $"{s.Host}:{s.Port}" };
        if (s.JumpSessionId is Guid jid && AppData.Sessions.FirstOrDefault(x => x.Id == jid) is { } j) sub.Add("↳ " + j.Name);
        if (!s.IsSerial && s.Tunnels.Count > 0) sub.Add("⇄ " + s.Tunnels.Count);
        var texts = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) };
        texts.Children.Add(new TextBlock { Text = (s.Favorite ? "★ " : "") + s.Name, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var subText = new TextBlock { Text = string.Join("  ·  ", sub), FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis };
        Res(subText, TextBlock.ForegroundProperty, "Horton.Muted");
        texts.Children.Add(subText);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        Grid.SetColumn(texts, 1);
        grid.Children.Add(avatar);
        grid.Children.Add(texts);
        if (IsConnected(s))
        {
            // A small green dot (fits a narrow column); the word is in its tooltip.
            var dot = new Border
            {
                Width = 10, Height = 10, CornerRadius = new CornerRadius(5), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0), Background = new SolidColorBrush(Color.Parse("#2DA44E"))
            };
            ToolTip.SetTip(dot, Loc.T("St_Connected"));
            Grid.SetColumn(dot, 2);
            grid.Children.Add(dot);
        }
        var card = new Border
        {
            CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(10, 8),
            Margin = new Thickness(0, 3, 4, 3), HorizontalAlignment = HorizontalAlignment.Stretch, Child = grid
        };
        card.Classes.Add("hcard");
        Res(card, Border.BackgroundProperty, "Horton.Card");
        Res(card, Border.BorderBrushProperty, "Horton.CardBorder");
        return card;
    }

    static Border ColorBar(double height) => new()
    {
        Width = 4, Height = height, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 6, 0),
        VerticalAlignment = VerticalAlignment.Center
    };

    static Control SessionHeader(SessionEntry s)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        if (TabColors.Brush(s.TabColor) is { } b)
        {
            var bar = ColorBar(14);
            bar.Background = b;
            sp.Children.Add(bar);
        }
        if (SessionIcons.Of(s, 15) is { } icon)
        {
            icon.Margin = new Thickness(0, 0, 6, 0);
            sp.Children.Add(icon);
            sp.Children.Add(new TextBlock { Text = s.Name, VerticalAlignment = VerticalAlignment.Center });
        }
        else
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

    // ----- folders in the side panel: closed ones are remembered between starts -----

    HashSet<string>? _collapsedSet;
    HashSet<string> _collapsedGroups => _collapsedSet ??= new HashSet<string>(AppData.Settings.CollapsedGroups);

    void SetGroupCollapsed(string tag, bool collapsed)
    {
        bool changed = collapsed ? _collapsedGroups.Add(tag) : _collapsedGroups.Remove(tag);
        if (!changed) return;
        AppData.Settings.CollapsedGroups = _collapsedGroups.OrderBy(t => t).ToList();
        try { AppData.SaveSettings(); } catch { }
    }

    void SetAllGroups(bool expanded)
    {
        bool filtering = (SessionFilter.Text ?? "").Trim().Length > 0;
        foreach (var gi in SessionTree.Items.OfType<TreeViewItem>().Where(i => i.Tag is string))
        {
            gi.IsExpanded = expanded;
            // While filtering the change is not saved by the item itself: save it here.
            if (filtering) SetGroupCollapsed((string)gi.Tag!, !expanded);
        }
    }

    void CollapseAllGroups_Click(object? sender, RoutedEventArgs e) => SetAllGroups(false);

    // The same for the pinned command folders (right side)
    HashSet<string>? _collapsedCmdSet;
    HashSet<string> _collapsedCmdGroups => _collapsedCmdSet ??= new HashSet<string>(AppData.Settings.CollapsedCommandGroups);

    void SetCmdGroupCollapsed(string tag, bool collapsed)
    {
        bool changed = collapsed ? _collapsedCmdGroups.Add(tag) : _collapsedCmdGroups.Remove(tag);
        if (!changed) return;
        AppData.Settings.CollapsedCommandGroups = _collapsedCmdGroups.OrderBy(t => t).ToList();
        try { AppData.SaveSettings(); } catch { }
    }

    void SetAllCmdGroups(bool expanded)
    {
        bool filtering = (CommandFilter.Text ?? "").Trim().Length > 0;
        foreach (var gi in CommandTree.Items.OfType<TreeViewItem>().Where(i => i.Tag is string))
        {
            gi.IsExpanded = expanded;
            if (filtering) SetCmdGroupCollapsed((string)gi.Tag!, !expanded);
        }
    }

    void CollapseAllCmdGroups_Click(object? sender, RoutedEventArgs e) => SetAllCmdGroups(false);
    void ExpandAllCmdGroups_Click(object? sender, RoutedEventArgs e) => SetAllCmdGroups(true);
    void ExpandAllGroups_Click(object? sender, RoutedEventArgs e) => SetAllGroups(true);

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

        OpenTab(s); // temporary session: not in the saved list until "Save to sessions…"
    }

    // ================= Tabs =================

    void OpenTab(SessionEntry s)
    {
        if (AppData.Sessions.Any(x => x.Id == s.Id))
        {
            s.LastUsed = DateTime.Now;
            AppData.SaveSessions();
            RefreshSessions();
        }

        var view = new TerminalView(s);

        // Header: [color] [broadcast checkbox] [state dot] name [✕]
        var header = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent };
        var dot = new Avalonia.Controls.Shapes.Ellipse { Width = 8, Height = 8, Fill = Brushes.Orange, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        var close = new Button
        {
            Content = "✕", Padding = new Thickness(5, 0), Margin = new Thickness(8, 0, 0, 0), FontSize = 11,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center
        };
        var bc = new CheckBox { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0), IsVisible = _broadcast, MinWidth = 0 };
        ToolTip.SetTip(bc, Loc.T("Bc_TabTip"));
        bc.IsCheckedChanged += (_, _) => { view.InBroadcast = bc.IsChecked == true; UpdateBroadcastUi(); };
        var colorBar = ColorBar(16);
        void ApplyColor()
        {
            var b = TabColors.Brush(view.Session.TabColor);
            colorBar.IsVisible = b != null;
            colorBar.Background = b;
        }
        ApplyColor();
        var title = new TextBlock { Text = s.Name, VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(colorBar);
        header.Children.Add(bc);
        header.Children.Add(dot);
        header.Children.Add(title);
        header.Children.Add(close);

        var tab = new TabItem { Header = header, Tag = bc };
        _views[tab] = view;
        view.IsVisible = false;
        TermHost.Children.Add(view);
        ToolTip.SetTip(tab, s.Address);
        _tabColorRefresh[tab] = ApplyColor;

        // Rename (double click on the tab, or the menu): only this tab, the saved session keeps its name.
        async void RenameTab()
        {
            var r = await Dialogs.Prompt(Loc.T("Tab_Rename"), Loc.T("Tab_RenamePrompt"), initial: title.Text ?? "", owner: this);
            if (r == null) return;
            var newName = r.Trim();
            title.Text = newName.Length > 0 ? newName : view.Session.Name;
        }
        header.DoubleTapped += (_, e) => { RenameTab(); e.Handled = true; };
        // Drag the tab header sideways to reorder
        header.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(header).Properties.IsLeftButtonPressed) return;
            _dragTab = tab;
            _dragStart = e.GetPosition(Tabs);
            _dragging = false;
        };
        header.PointerMoved += (_, e) => DragTabMove(e);
        header.PointerReleased += (_, e) =>
        {
            if (_dragging) e.Pointer.Capture(null);
            EndTabDrag();
        };
        header.PointerCaptureLost += (_, _) => EndTabDrag();
        // Middle click closes the tab
        header.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Middle) _ = CloseTab(tab); };

        view.UserInput += MirrorInput;
        view.Shortcut += HandleShortcut;
        view.FullscreenRequested += () => ToggleTabFullscreen(view);
        view.PaneCreated += pane => pane.Shortcut += HandleShortcut;
        view.BroadcastToggleRequested += () => SetBroadcast(!_broadcast);
        view.FocusedPaneChanged += () =>
        {
            if (ReferenceEquals(Tabs.SelectedItem, tab) && CmdOnlyActive.IsChecked == true) RefreshCommands();
            UpdateStatus();
        };
        close.Click += (_, _) => _ = CloseTab(tab);

        header.ContextMenu = BuildTabMenu(tab, view, RenameTab);

        view.StateChanged += () =>
        {
            dot.Fill = view.State switch
            {
                TabState.Connected => Brushes.LimeGreen,
                TabState.Connecting => Brushes.Orange,
                _ => Brushes.IndianRed
            };
            UpdateBroadcastUi();
            UpdateStatus();
            if (_layout.SessionCards) RefreshSessions(); // the cards show who is connected
        };

        Tabs.Items.Add(tab);
        Tabs.SelectedItem = tab;
        UpdateEmpty();
    }

    ContextMenu BuildTabMenu(TabItem tab, TerminalView view, Action rename)
    {
        var s = view.Session;
        var ctx = new ContextMenu();
        // command: a Keymap id; the menu shows its current gesture (read when the menu opens)
        MenuItem Item(string header, Action click, string? command = null)
        {
            var mi = new MenuItem { Header = header };
            if (command != null) mi.AttachedToVisualTree += (_, _) => mi.InputGesture = Keymap.Gesture(command);
            mi.Click += (_, _) => click();
            return mi;
        }

        var miRename = Item(Loc.T("Tab_Rename") + "…", rename);
        var miColor = new MenuItem { Header = Loc.T("Tab_Color") };
        var colorItems = new List<MenuItem>();
        foreach (var (hex, key) in TabColors.All)
        {
            var h = hex;
            var item = new MenuItem { Header = Loc.T(key), ToggleType = MenuItemToggleType.CheckBox };
            if (TabColors.Brush(hex) is { } swatch)
                item.Icon = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(2), Background = swatch };
            item.Click += (_, _) => SetSessionColor(view.Session, h);
            colorItems.Add(item);
        }
        miColor.ItemsSource = colorItems;
        var miLeft = Item(Loc.T("Tab_MoveLeft"), () => MoveTab(tab, Tabs.Items.IndexOf(tab) - 1), "moveleft");
        var miRight = Item(Loc.T("Tab_MoveRight"), () => MoveTab(tab, Tabs.Items.IndexOf(tab) + 1), "moveright");
        var miSplitR = Item(Loc.T("Split_Right"), () => view.Split(view.Session, vertical: false), "split");
        var miSplitD = Item(Loc.T("Split_Down"), () => view.Split(view.Session, vertical: true));
        var miSplitOther = new MenuItem { Header = Loc.T("Split_Other") };
        var miSplitClose = Item(Loc.T("Split_Close"), () => _ = view.CloseSplit(ask: true));
        var miRe = Item(Loc.T("Menu_Reconnect"), view.Reconnect, "reconnect");
        var miDup = Item(Loc.T("Menu_DuplicateTab"), () => OpenTab(view.Session), "dup");
        var miSearch = Item(Loc.T("Menu_Search"), () => { Tabs.SelectedItem = tab; view.OpenSearch(); }, "search");
        var miFiles = Item(Loc.T("Menu_Files"), () => { Tabs.SelectedItem = tab; view.ToggleFiles(); }, "files");
        miFiles.IsEnabled = !s.IsSerial; // VNC: over its SSH session, or the VNC server's own file transfer
        var miAi = Item(Loc.T("Mn_Ai"), () => { Tabs.SelectedItem = tab; view.FocusedPane.ToggleAi(); }, "ai");
        // A VNC tab is a picture: no terminal tools there
        miAi.IsEnabled = miSearch.IsEnabled = !s.IsVnc;
        var miSave = Item(Loc.T("Menu_SaveSession"), async () =>
        {
            var r = await SessionDialog.Ask(this, view.Session.Clone()); // same Id: the menu item hides afterwards
            if (r == null) return;
            AppData.Sessions.Add(r);
            AppData.SaveSessions();
            RefreshSessions();
        });
        var miBreak = Item(Loc.T("Menu_Break"), view.SendBreak);
        miBreak.IsVisible = s.IsSerial;
        var miLog = new MenuItem { Header = Loc.T("Menu_Log"), ToggleType = MenuItemToggleType.CheckBox };
        miLog.Click += (_, _) => { if (view.IsLogging) view.StopLog(); else view.StartLog(); };
        var miLogDir = Item(Loc.T("Menu_LogFolder"), OpenLogFolder);
        var miClose = Item(Loc.T("Menu_CloseTab"), () => _ = CloseTab(tab), "close");
        var miCloseOthers = Item(Loc.T("Menu_CloseOtherTabs"), () => _ = CloseTabs(Tabs.Items.OfType<TabItem>().Where(t => !ReferenceEquals(t, tab))));
        var miCloseAll = Item(Loc.T("Menu_CloseAllTabs"), () => _ = CloseTabs(Tabs.Items.OfType<TabItem>()));

        ctx.ItemsSource = new Control[]
        {
            miRename, miColor, miLeft, miRight, new Separator(),
            miSplitR, miSplitD, miSplitOther, miSplitClose, new Separator(),
            miRe, miDup, miFiles, miAi, miSearch, miSave, miBreak, new Separator(),
            miLog, miLogDir, new Separator(), miClose, miCloseOthers, miCloseAll
        };

        ctx.Opening += (_, _) =>
        {
            bool split = view.Pane != null;
            miSplitR.IsEnabled = miSplitD.IsEnabled = miSplitOther.IsEnabled = !split && !s.IsVnc;
            miSplitClose.IsVisible = split;
            miLog.IsEnabled = !s.IsVnc;
            miRe.IsEnabled = view.State == TabState.Disconnected;
            miBreak.IsEnabled = view.State == TabState.Connected;
            miCloseOthers.IsEnabled = Tabs.Items.Count > 1;
            miSave.IsVisible = !AppData.Sessions.Any(x => x.Id == view.Session.Id);
            miLog.IsChecked = view.IsLogging;
            for (int i = 0; i < colorItems.Count; i++)
                colorItems[i].IsChecked = string.Equals(TabColors.All[i].Hex, view.Session.TabColor, StringComparison.OrdinalIgnoreCase);
            miSplitOther.ItemsSource = AppData.Sessions
                .OrderBy(x => x.Group, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(o =>
                {
                    var mi = new MenuItem { Header = (o.IsSerial ? "🔌 " : "🖥 ") + o.Name + (o.Group.Length > 0 ? $"   ({o.Group})" : "") };
                    mi.Click += (_, _) => view.Split(o, vertical: false);
                    return mi;
                }).ToList();
        };
        return ctx;
    }

    /// <summary>
    /// Closes several tabs; asks once when some of them are connected ("all" / "the others" in the tab menu).
    /// </summary>
    async Task CloseTabs(IEnumerable<TabItem> tabs)
    {
        var list = tabs.ToList();
        if (list.Count == 0) return;
        int connected = list.Count(t => _views.TryGetValue(t, out var v) && v.State == TabState.Connected);
        if (connected > 0 && !await Dialogs.Confirm(AppInfo.Name, Loc.T("Confirm_CloseTabs", list.Count, connected), warning: true, owner: this))
            return;
        foreach (var t in list) await CloseTab(t, ask: false);
    }

    async void CloseAllTabs_Click(object? sender, RoutedEventArgs e) => await CloseTabs(Tabs.Items.OfType<TabItem>());

    // ----- one tab full screen (VNC): everything else is hidden, nothing is moved -----
    // (Moving a web view to another window would reload it and break the connection, so the tab stays
    // where it is: its siblings are hidden, its cells widened, margins removed, the window full screen.)

    List<Action>? _fullscreenUndo;
    TerminalView? _fullscreenView;

    void ToggleTabFullscreen(TerminalView view)
    {
        if (_fullscreenUndo != null)
        {
            var was = _fullscreenView;
            for (int i = _fullscreenUndo.Count - 1; i >= 0; i--) _fullscreenUndo[i]();
            _fullscreenUndo = null;
            _fullscreenView = null;
            was?.SetFullscreenState(false);
            was?.FocusTerminal();
            return;
        }
        var undo = new List<Action>();
        var state = WindowState;
        WindowState = WindowState.FullScreen;
        undo.Add(() => WindowState = state);

        Control child = view;
        while (child.Parent is Control parent && parent is not Window)
        {
            if (parent is Panel panel)
                foreach (var sib in panel.Children.ToList())
                    if (!ReferenceEquals(sib, child) && sib.IsVisible)
                    {
                        sib.IsVisible = false;
                        undo.Add(() => sib.IsVisible = true);
                    }
            if (parent is Grid grid)
            {
                var c = child;
                int r = Grid.GetRow(c), col = Grid.GetColumn(c), rs = Grid.GetRowSpan(c), cs = Grid.GetColumnSpan(c);
                Grid.SetRow(c, 0); Grid.SetColumn(c, 0);
                Grid.SetRowSpan(c, Math.Max(1, grid.RowDefinitions.Count));
                Grid.SetColumnSpan(c, Math.Max(1, grid.ColumnDefinitions.Count));
                undo.Add(() => { Grid.SetRow(c, r); Grid.SetColumn(c, col); Grid.SetRowSpan(c, rs); Grid.SetColumnSpan(c, cs); });
            }
            if (parent is Border b)
            {
                var (pad, bt, cr) = (b.Padding, b.BorderThickness, b.CornerRadius);
                b.Padding = default; b.BorderThickness = default; b.CornerRadius = default;
                undo.Add(() => { b.Padding = pad; b.BorderThickness = bt; b.CornerRadius = cr; });
            }
            else if (parent is Avalonia.Controls.Primitives.TemplatedControl tc)
            {
                var pad = tc.Padding;
                tc.Padding = default;
                undo.Add(() => tc.Padding = pad);
            }
            var ch = child;
            var m = ch.Margin;
            ch.Margin = default;
            undo.Add(() => ch.Margin = m);
            child = parent;
        }
        var top = child;
        var tm = top.Margin;
        top.Margin = default;
        undo.Add(() => top.Margin = tm);

        _fullscreenUndo = undo;
        _fullscreenView = view;
        view.SetFullscreenState(true);
        view.FocusTerminal();
    }

    async Task CloseTab(TabItem tab, bool ask = true)
    {
        if (_views.TryGetValue(tab, out var vf) && ReferenceEquals(vf, _fullscreenView)) ToggleTabFullscreen(vf);
        if (_views.TryGetValue(tab, out var v))
        {
            if (ask && v.State == TabState.Connected &&
                !await Dialogs.Confirm(AppInfo.Name, Loc.T("Confirm_CloseTab", v.Session.Name), owner: this))
                return;
            v.Dispose();
            TermHost.Children.Remove(v);
            _views.Remove(tab);
        }
        Tabs.Items.Remove(tab);
        _tabColorRefresh.Remove(tab);
        UpdateEmpty();
        UpdateBroadcastUi();
    }

    void UpdateEmpty()
    {
        bool any = Tabs.Items.Count > 0;
        Tabs.IsVisible = any;
        EmptyHint.IsVisible = !any;
        UpdateStatus();
        if (_layout.SessionCards) RefreshSessions(); // a closed tab: its card is no longer "connected"
    }

    /// <summary>The status line: what the active tab is connected to (shown by the layouts that have one).</summary>
    void UpdateStatus()
    {
        var v = Updater.Current;
        StatusRight.Text = $"{AppInfo.Name} {v.Major}.{v.Minor}.{v.Build}";
        var t = ActiveTerminal;
        if (t == null) { StatusLeft.Text = Loc.T("St_NoTab"); return; }
        var s = t.Session;
        var state = Loc.T(t.State switch { TabState.Connected => "St_Connected", TabState.Connecting => "St_Connecting", _ => "St_Disconnected" });
        var user = t.LoginUser ?? s.User;
        var where = s.IsSerial || s.IsVnc ? s.Address : "SSH " + (string.IsNullOrEmpty(user) ? "" : user + "@") + $"{s.Host}:{s.Port}";
        var parts = new List<string> { "● " + state, where };
        if (!s.IsSerial && s.Tunnels.Count > 0) parts.Add("⇄ " + Loc.T("St_Tunnels", s.Tunnels.Count));
        if (ActiveTab?.IsSplit == true) parts.Add(Loc.T("St_Split"));
        if (_broadcast) parts.Add(Loc.T("St_Broadcast"));
        if (t.IsLogging) parts.Add(Loc.T("St_Log"));
        StatusLeft.Text = string.Join("   ·   ", parts);
    }

    /// <summary>Terminal of each tab (kept in TermHost, not in TabItem.Content).</summary>
    readonly Dictionary<TabItem, TerminalView> _views = new();

    /// <summary>The tab's main terminal.</summary>
    TerminalView? ActiveTab => Tabs.SelectedItem is TabItem t && _views.TryGetValue(t, out var v) ? v : null;

    /// <summary>The terminal that gets commands: in a split tab, the half that has the focus.</summary>
    TerminalView? ActiveTerminal => ActiveTab?.FocusedPane;

    void Tabs_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, Tabs)) return;
        foreach (var (tab, view) in _views) view.IsVisible = ReferenceEquals(tab, Tabs.SelectedItem);
        if (CmdOnlyActive.IsChecked == true) RefreshCommands(); // the list follows the active machine
        UpdateStatus();
        if (ActiveTerminal == null) return;
        // While a tab header is held down (maybe a drag starts), the terminal does not take the focus yet:
        // on Linux the web view would take the mouse away and the drag would stop. Done on release instead.
        if (_dragTab != null) { _focusAfterRelease = true; return; }
        FocusActiveSoon();
    }

    bool _focusAfterRelease;

    void FocusActiveSoon()
    {
        Dispatcher.UIThread.Post(() =>
        {
            ActiveTab?.Refresh();
            ActiveTerminal?.FocusTerminal();
        }, DispatcherPriority.Background);
    }

    // ================= Tab order and colors =================

    TabItem? _dragTab;
    Point _dragStart;
    bool _dragging;

    void EndTabDrag()
    {
        _dragTab = null;
        _dragging = false;
        if (_focusAfterRelease)
        {
            _focusAfterRelease = false;
            FocusActiveSoon();
        }
    }

    /// <summary>While a tab header is dragged: when the mouse is over another tab, the dragged one moves there.</summary>
    void DragTabMove(PointerEventArgs e)
    {
        if (_dragTab == null) return;
        var pos = e.GetPosition(Tabs);
        if (!_dragging)
        {
            if (Math.Abs(pos.X - _dragStart.X) < 8) return;
            _dragging = true;
            e.Pointer.Capture(_dragTab.Header as IInputElement);
        }
        foreach (var t in Tabs.Items.OfType<TabItem>())
        {
            if (ReferenceEquals(t, _dragTab)) continue;
            var topLeft = t.TranslatePoint(new Point(0, 0), Tabs);
            if (topLeft == null) continue;
            if (pos.X >= topLeft.Value.X && pos.X < topLeft.Value.X + t.Bounds.Width)
            {
                // The other tab jumps to the dragged one's place: the dragged header stays in the window
                // (taking it out would end the drag) and the selected tab does not change.
                int from = Tabs.Items.IndexOf(_dragTab), to = Tabs.Items.IndexOf(t);
                Tabs.Items.RemoveAt(to);
                Tabs.Items.Insert(from, t);
                break;
            }
        }
    }

    readonly Dictionary<TabItem, Action> _tabColorRefresh = new();

    void MoveTab(TabItem tab, int to)
    {
        int from = Tabs.Items.IndexOf(tab);
        if (from < 0 || to < 0 || to >= Tabs.Items.Count || from == to) return;
        Tabs.Items.RemoveAt(from);
        Tabs.Items.Insert(to, tab);
        Tabs.SelectedItem = tab;
    }

    /// <summary>The color belongs to the session: every tab of it and the list entry change; saved if the session is saved.</summary>
    void SetSessionColor(SessionEntry session, string? hex)
    {
        session.TabColor = hex;
        var stored = AppData.Sessions.FirstOrDefault(x => x.Id == session.Id);
        if (stored != null)
        {
            stored.TabColor = hex;
            AppData.SaveSessions();
        }
        foreach (var (tab, view, _) in TabParts())
            if (view.Session.Id == session.Id)
            {
                view.Session.TabColor = hex;
                if (_tabColorRefresh.TryGetValue(tab, out var refresh)) refresh();
            }
        RefreshSessions();
    }

    // ================= Broadcast (typing into several tabs) =================

    bool _broadcast;
    static readonly IBrush BroadcastTabBrush = new ImmutableSolidColorBrush(Color.FromArgb(0x60, 0xD3, 0x54, 0x00));

    IEnumerable<(TabItem Tab, TerminalView View, CheckBox Box)> TabParts() =>
        Tabs.Items.OfType<TabItem>()
            .Where(t => _views.ContainsKey(t) && t.Tag is CheckBox)
            .Select(t => (t, _views[t], (CheckBox)t.Tag!));

    void BcToggle_Click(object? sender, RoutedEventArgs e) => SetBroadcast(BcToggle.IsChecked == true);
    void BcOff_Click(object? sender, RoutedEventArgs e) => SetBroadcast(false);
    void MiBroadcast_Click(object? sender, RoutedEventArgs e) => SetBroadcast(!_broadcast);

    void SetBroadcast(bool on)
    {
        _broadcast = on;
        BcToggle.IsChecked = on;
        MiBroadcast.IsChecked = on;
        foreach (var (_, view, box) in TabParts())
        {
            box.IsVisible = on;
            // Switching on: every connected tab takes part (untick the ones you do not want).
            // Switching off: nobody takes part, so nothing is left armed for next time.
            box.IsChecked = on && view.State == TabState.Connected;
            view.InBroadcast = box.IsChecked == true;
        }
        UpdateBroadcastUi();
        ActiveTerminal?.FocusTerminal();
    }

    void UpdateBroadcastUi()
    {
        int n = 0;
        foreach (var (tab, view, _) in TabParts())
        {
            bool active = _broadcast && view.InBroadcast;
            if (active && view.State == TabState.Connected) n++;
            if (tab.Header is Panel p) p.Background = active ? BroadcastTabBrush : Brushes.Transparent;
        }
        BcBanner.IsVisible = _broadcast;
        BcBannerText.Text = Loc.T("Bc_Banner", n);
    }

    /// <summary>What is typed into a ticked tab goes to every other ticked, connected tab too.</summary>
    void MirrorInput(TerminalView source, string text)
    {
        if (!_broadcast || !source.InBroadcast) return;
        foreach (var (_, view, _) in TabParts())
            if (!ReferenceEquals(view, source) && view.InBroadcast)
                view.SendMirrored(text);
    }

    // ================= Commands (right) =================

    void RefreshCommands()
    {
        var filter = (CommandFilter.Text ?? "").Trim();
        var collapsed = _collapsedCmdGroups; // remembered between starts (settings)
        CommandTree.Items.Clear();

        // "Only for the active machine": commands bound to other machines/folders are hidden.
        var active = CmdOnlyActive.IsChecked == true ? ActiveTerminal?.Session : null;
        var list = AppData.Commands.Where(c => active == null || c.AppliesTo(active)).Where(c => filter.Length == 0
            || c.Title.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || c.Command.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || (c.Description?.Contains(filter, StringComparison.CurrentCultureIgnoreCase) ?? false));

        var mono = new FontFamily("Cascadia Mono, Consolas, DejaVu Sans Mono, Menlo, monospace");
        foreach (var g in list.GroupBy(c => c.Group).OrderBy(g => g.Key.Length == 0).ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            TreeViewItem? parent = null;
            if (g.Key.Length > 0)
            {
                parent = new TreeViewItem
                {
                    Header = new TextBlock { Text = "📁 " + g.Key, FontWeight = FontWeight.SemiBold },
                    Tag = g.Key,
                    IsExpanded = filter.Length > 0 || !collapsed.Contains(g.Key)
                };
                var folder = parent;
                var key = g.Key;
                folder.PropertyChanged += (_, e) =>
                {
                    if (e.Property != TreeViewItem.IsExpandedProperty || (CommandFilter.Text ?? "").Trim().Length > 0) return;
                    SetCmdGroupCollapsed(key, !folder.IsExpanded);
                };
                CommandTree.Items.Add(parent);
            }
            foreach (var c in g)
            {
                var sp = new StackPanel { Margin = new Thickness(0, 1, 0, 3) };
                sp.Children.Add(new TextBlock
                {
                    Text = c.Title + (CommandVars.Prompts(c.Command).Count > 0 ? "  ✎" : "") + (c.IsScoped ? "  📌" : ""),
                    FontWeight = FontWeight.Medium
                });
                sp.Children.Add(new TextBlock
                {
                    Text = c.Command.Replace("\r", "").Replace("\n", " ⏎ "),
                    FontFamily = mono, FontSize = 11.5, Foreground = Brushes.Gray,
                    TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 600
                });
                var item = new TreeViewItem { Header = sp, Tag = c, Cursor = new Cursor(StandardCursorType.Hand) };
                ToolTip.SetTip(item, c.Command + (c.Description != null ? "\n\n" + c.Description : "")
                                     + (c.IsScoped ? "\n\n📌 " + Loc.T("Cmd_ScopeTip", ScopeText(c)) : ""));
                if (parent != null) parent.Items.Add(item); else CommandTree.Items.Add(item);
            }
        }
    }

    static string ScopeText(CommandEntry c) =>
        string.Join(", ", c.ShowForGroups.Select(g => "📁 " + g)
            .Concat(c.ShowForSessions.Select(id => AppData.Sessions.FirstOrDefault(s => s.Id == id)?.Name).OfType<string>()));

    CommandEntry? SelectedCommand => (CommandTree.SelectedItem as TreeViewItem)?.Tag as CommandEntry;

    TreeViewItem? _cmdPressed;

    void CommandTree_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var item = ItemOf(e.Source);
        var p = e.GetCurrentPoint(CommandTree).Properties;
        if (p.IsRightButtonPressed && item != null) CommandTree.SelectedItem = item;
        // Only a click on a command (not on a folder or its expander arrow) inserts it.
        _cmdPressed = p.IsLeftButtonPressed && item?.Tag is CommandEntry && (e.Source as Visual)?.FindAncestorOfType<Avalonia.Controls.Primitives.ToggleButton>(includeSelf: true) == null ? item : null;
    }

    void CommandTree_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        var item = ItemOf(e.Source);
        if (e.InitialPressMouseButton == MouseButton.Left && item != null && ReferenceEquals(item, _cmdPressed) && item.Tag is CommandEntry c)
            _ = InsertCommand(c, run: false);
        _cmdPressed = null;
    }

    async Task InsertCommand(CommandEntry c, bool run)
    {
        var t = ActiveTerminal;
        if (t == null || t.State != TabState.Connected)
        {
            // No connected terminal: copy instead, so the click is still useful.
            await CopyText(c.Command);
            ShowCmdHint(Loc.T("Cmd_CopiedNoTerminal"));
            return;
        }
        var answers = await AskVariables(c);
        if (answers == null) return; // cancelled

        // Broadcast: every ticked tab gets the command with its own {host}, {user} ...
        var targets = _broadcast && t.InBroadcast
            ? TabParts().Select(p => p.View).Where(v => v.InBroadcast && v.State == TabState.Connected).ToList()
            : new List<TerminalView> { t };
        foreach (var v in targets)
        {
            var text = CommandVars.Expand(c.Command, v.Session, answers);
            v.SendCommand(run ? text + "\r" : text);
        }
        t.FocusTerminal();
    }

    // Last answers to {?Label} questions, offered again next time (this run only).
    readonly Dictionary<string, string> _lastAnswers = new(StringComparer.CurrentCultureIgnoreCase);

    /// <summary>Asks the {?Label} questions of a command. Null if the user cancelled.</summary>
    async Task<Dictionary<string, string>?> AskVariables(CommandEntry c)
    {
        var answers = new Dictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var (label, def) in CommandVars.Prompts(c.Command))
        {
            var initial = _lastAnswers.TryGetValue(label, out var last) ? last : def;
            var r = await Dialogs.Prompt(c.Title, label + ":", initial: initial, owner: this);
            if (r == null) return null;
            answers[label] = r;
            _lastAnswers[label] = r;
        }
        return answers;
    }

    async Task CopyText(string text)
    {
        try { if (Clipboard is { } cb) await cb.SetTextAsync(text); } catch { }
    }

    DispatcherTimer? _hintTimer;

    /// <summary>Shows a short message in place of the hint under the command list for 2 seconds.</summary>
    void ShowCmdHint(string text)
    {
        CmdHint.Text = text;
        CmdHint.Foreground = Brushes.Orange;
        _hintTimer?.Stop();
        _hintTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _hintTimer.Tick += (_, _) =>
        {
            _hintTimer?.Stop();
            CmdHint.Text = Loc.T("Pane_CommandsHint");
            CmdHint.Foreground = Brushes.Gray;
        };
        _hintTimer.Start();
    }

    void CommandInsert_Click(object? sender, RoutedEventArgs e) { if (SelectedCommand is { } c) _ = InsertCommand(c, false); }
    void CommandRun_Click(object? sender, RoutedEventArgs e) { if (SelectedCommand is { } c) _ = InsertCommand(c, true); }
    void CommandCopy_Click(object? sender, RoutedEventArgs e) { if (SelectedCommand is { } c) _ = CopyText(c.Command); }

    async void NewCommand_Click(object? sender, RoutedEventArgs e)
    {
        var entry = new CommandEntry();
        if (CommandTree.SelectedItem is TreeViewItem { Tag: string g }) entry.Group = g;
        else if (SelectedCommand is { } cur) entry.Group = cur.Group;
        var r = await CommandDialog.Ask(this, entry);
        if (r == null) return;
        AppData.Commands.Add(r);
        AppData.SaveCommands();
        RefreshCommands();
    }

    async void CommandEdit_Click(object? sender, RoutedEventArgs e)
    {
        if (SelectedCommand is not { } c) return;
        var r = await CommandDialog.Ask(this, c);
        if (r == null) return;
        var i = AppData.Commands.FindIndex(x => x.Id == c.Id);
        if (i >= 0) AppData.Commands[i] = r;
        AppData.SaveCommands();
        RefreshCommands();
    }

    async void CommandDelete_Click(object? sender, RoutedEventArgs e)
    {
        if (SelectedCommand is not { } c) return;
        if (!await Dialogs.Confirm(AppInfo.Name, Loc.T("Confirm_DeleteCommand", c.Title), warning: true, owner: this)) return;
        AppData.Commands.RemoveAll(x => x.Id == c.Id);
        AppData.SaveCommands();
        RefreshCommands();
    }

    // ================= Terminal menu and toolbar =================

    void UpdateTerminalMenu()
    {
        var t = ActiveTerminal;
        MiFiles.IsEnabled = t != null && !t.Session.IsSerial;
        MiSearch.IsEnabled = t != null && !t.Session.IsVnc;
        MiLog.IsEnabled = t != null && !t.Session.IsVnc;
        MiAi.IsEnabled = t != null && !t.Session.IsVnc;
        MiLog.IsChecked = t?.IsLogging == true;
        MiReconnect.IsEnabled = t?.State == TabState.Disconnected;
        MiBroadcast.IsChecked = _broadcast;
        bool split = ActiveTab?.Pane != null;
        MiSplitRight.IsEnabled = MiSplitDown.IsEnabled = ActiveTab != null && !split && !ActiveTab.Session.IsVnc;
        MiSplitClose.IsEnabled = split;
    }

    void MiSearch_Click(object? sender, RoutedEventArgs e) => ActiveTerminal?.OpenSearch();

    void Files_Click(object? sender, RoutedEventArgs e)
    {
        if (ActiveTerminal is { } t) t.ToggleFiles();
        else _ = Dialogs.Message("SFTP", Loc.T("Files_NoTab"), this);
    }
    void MiReconnect_Click(object? sender, RoutedEventArgs e) => ActiveTerminal?.Reconnect();

    void Ai_Click(object? sender, RoutedEventArgs e)
    {
        if (ActiveTerminal is { } t) t.ToggleAi();
        else _ = Dialogs.Message(Loc.T("Ai_Title"), Loc.T("Ai_NoTab"), this);
    }

    async void AiSettings_Click(object? sender, RoutedEventArgs e) => await AiSettingsDialog.Open(this);

    async void AiLogOpen_Click(object? sender, RoutedEventArgs e) => await AiLogViewer.OpenAsync(this);
    void MiSplitRight_Click(object? sender, RoutedEventArgs e) { if (ActiveTab is { } m) m.Split(m.Session, vertical: false); }
    void MiSplitDown_Click(object? sender, RoutedEventArgs e) { if (ActiveTab is { } m) m.Split(m.Session, vertical: true); }
    void MiSplitClose_Click(object? sender, RoutedEventArgs e) { if (ActiveTab is { } m) _ = m.CloseSplit(ask: true); }

    void MiLog_Click(object? sender, RoutedEventArgs e)
    {
        if (ActiveTerminal is not { } t) return;
        if (t.IsLogging) t.StopLog(); else t.StartLog();
    }

    static void OpenLogFolder() => OpenFolder(TerminalView.LogFolder);

    static void OpenFolder(string path)
    {
        try
        {
            System.IO.Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch { }
    }

    void OpenLogFolder_Click(object? sender, RoutedEventArgs e) => OpenLogFolder();
    void OpenDataFolder_Click(object? sender, RoutedEventArgs e) => OpenFolder(Storage.DataDir);

    void FontMinus_Click(object? sender, RoutedEventArgs e) => ChangeFont(-1);
    void FontPlus_Click(object? sender, RoutedEventArgs e) => ChangeFont(+1);

    void ChangeFont(int delta)
    {
        var s = AppData.Settings;
        s.FontSize = Math.Clamp(s.FontSize + delta, 8, 32);
        foreach (var (_, view, _) in TabParts()) view.SetFontSize(s.FontSize);
        AppData.SaveSettings();
    }

    async void Appearance_Click(object? sender, RoutedEventArgs e) =>
        await AppearanceDialog.Show(this, () =>
        {
            foreach (var (_, view, _) in TabParts()) view.ApplyAppearance();
        });

    // ================= Keyboard shortcuts =================

    /// <summary>Shortcuts while an app control has the focus (the terminal sends its own via HandleShortcut).</summary>
    void Window_KeyDown(object? sender, KeyEventArgs e)
    {
        var mods = e.KeyModifiers;
        bool ctrl = mods.HasFlag(KeyModifiers.Control), shift = mods.HasFlag(KeyModifiers.Shift), alt = mods.HasFlag(KeyModifiers.Alt);
        var key = e.Key;
        // The user's key map first; copy / paste are the terminal's (in a text box the normal keys work).
        string? k = Keymap.Find(mods & (KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt), key);
        if (k is "copy" or "paste") k = null;
        // Fixed ones
        if (k == null && ctrl && !shift && !alt && key == Key.PageDown) k = "nexttab";
        else if (k == null && ctrl && !shift && !alt && key == Key.PageUp) k = "prevtab";
        else if (k == null && ctrl && shift && !alt && key is >= Key.D1 and <= Key.D9) k = "tab" + (key - Key.D0);
        if (k == null) return;
        HandleShortcut(k);
        e.Handled = true;
    }

    void HandleShortcut(string k)
    {
        switch (k)
        {
            case "nexttab": SwitchTab(+1); break;
            case "prevtab": SwitchTab(-1); break;
            case "close":
                // In a split tab with the second half active: close only that half.
                if (ActiveTab is { Pane: { } p } main && ReferenceEquals(main.FocusedPane, p)) _ = main.CloseSplit(ask: true);
                else if (Tabs.SelectedItem is TabItem t) _ = CloseTab(t);
                break;
            case "split": if (ActiveTab is { } st) st.Split(st.Session, vertical: false); break;
            case "quick": QuickBox.Focus(); break;
            case "new": NewSession_Click(this, new RoutedEventArgs()); break;
            case "dup": if (ActiveTerminal is { } v) OpenTab(v.Session); break;
            case "reconnect": ActiveTerminal?.Reconnect(); break;
            case "files": ActiveTerminal?.ToggleFiles(); break;
            case "ai": Ai_Click(this, new RoutedEventArgs()); break;
            case "search": ActiveTerminal?.OpenSearch(); break;
            case "bcast": SetBroadcast(!_broadcast); break;
            case "moveleft": if (Tabs.SelectedItem is TabItem ml) MoveTab(ml, Tabs.SelectedIndex - 1); break;
            case "moveright": if (Tabs.SelectedItem is TabItem mr) MoveTab(mr, Tabs.SelectedIndex + 1); break;
            case "fontup": ChangeFont(+1); break;
            case "fontdown": ChangeFont(-1); break;
            default:
                if (k.StartsWith("tab") && int.TryParse(k[3..], out var n) && n >= 1 && n <= Tabs.Items.Count)
                    Tabs.SelectedIndex = n - 1;
                break;
        }
    }

    void SwitchTab(int delta)
    {
        int c = Tabs.Items.Count;
        if (c < 2) return;
        Tabs.SelectedIndex = ((Tabs.SelectedIndex + delta) % c + c) % c;
    }

    async void Shortcuts_Click(object? sender, RoutedEventArgs e)
    {
        if (!await ShortcutsDialog.Open(this)) return;
        // Changed: menus and every open terminal (and split pane) follow.
        UpdateMenuGestures();
        foreach (var (_, view, _) in TabParts()) view.ApplyKeymap();
    }

    /// <summary>The menus show the current gestures (Keymap).</summary>
    void UpdateMenuGestures()
    {
        MiNewSession.InputGesture = Keymap.Gesture("new");
        MiQuick.InputGesture = Keymap.Gesture("quick");
        MiFiles.InputGesture = Keymap.Gesture("files");
        MiAi.InputGesture = Keymap.Gesture("ai");
        MiBroadcast.InputGesture = Keymap.Gesture("bcast");
        MiSearch.InputGesture = Keymap.Gesture("search");
        MiReconnect.InputGesture = Keymap.Gesture("reconnect");
        MiSplitRight.InputGesture = Keymap.Gesture("split");
    }

    // ================= Menus =================

    // The menu items are created once and only updated afterwards. Replacing ItemsSource from inside
    // a click handler (the theme/language change raises Changed while the submenu is still closing)
    // left the submenu unable to open again.
    readonly List<(string Mode, MenuItem Item)> _themeItems = new();
    readonly List<(string Code, MenuItem Item)> _langItems = new();

    void BuildThemeMenu()
    {
        if (_themeItems.Count == 0)
        {
            foreach (var m in AppTheme.Modes)
            {
                var mode = m;
                var mi = new MenuItem { ToggleType = MenuItemToggleType.Radio };
                mi.Click += (_, _) =>
                {
                    AppTheme.Apply(mode);
                    AppData.Settings.Theme = mode;
                    AppData.SaveSettings();
                };
                _themeItems.Add((mode, mi));
            }
            MiTheme.ItemsSource = _themeItems.Select(t => t.Item).ToList();
        }
        foreach (var (mode, mi) in _themeItems)
        {
            mi.Header = Loc.T("Theme_" + mode);
            mi.IsChecked = mode == AppTheme.Current;
        }
    }

    readonly List<(string Id, MenuItem Item)> _layoutItems = new();

    /// <summary>View > Layout: the choice is saved and applied at the next start (restart offered).</summary>
    void BuildLayoutMenu()
    {
        if (_layoutItems.Count == 0)
        {
            foreach (var id in MainLayout.Ids)
            {
                var lid = id;
                var mi = new MenuItem { ToggleType = MenuItemToggleType.Radio };
                mi.Click += async (_, _) =>
                {
                    var st = AppData.Settings;
                    if (st.Layout == lid) { BuildLayoutMenu(); return; }
                    st.Layout = lid;
                    AppData.SaveSettings();
                    BuildLayoutMenu();
                    if (lid == _layout.Id) return; // switched back to the one running now
                    if (await Dialogs.Confirm(Loc.T("Mn_Layout"), Loc.T("Layout_Restart"), owner: this))
                    {
                        _restartAfterClose = true;
                        _closeConfirmed = false;
                        Close();
                    }
                };
                _layoutItems.Add((lid, mi));
            }
            MiLayout.ItemsSource = _layoutItems.Select(t => t.Item).ToList();
        }
        foreach (var (id, mi) in _layoutItems)
        {
            mi.Header = Loc.T("Layout_" + id);
            mi.IsChecked = id == AppData.Settings.Layout;
        }
    }

    void BuildLangMenu()
    {
        if (_langItems.Count == 0)
        {
            foreach (var (code, name) in Loc.Languages)
            {
                var c = code;
                var mi = new MenuItem { Header = name, ToggleType = MenuItemToggleType.Radio };
                mi.Click += (_, _) =>
                {
                    AppData.Settings.Language = c;
                    AppData.SaveSettings();
                    if (BuiltInCommands.Relocalize(AppData.Commands)) AppData.SaveCommands();
                    Loc.Apply(c);
                };
                _langItems.Add((c, mi));
            }
            MiLang.ItemsSource = _langItems.Select(t => t.Item).ToList();
        }
        foreach (var (code, mi) in _langItems) mi.IsChecked = code == Loc.Current;
    }

    void About_Click(object? sender, RoutedEventArgs e) =>
        _ = Dialogs.Message(Loc.T("Tb_About"), Title + "\n\n" + Loc.T("About_Text"), this);

    void Exit_Click(object? sender, RoutedEventArgs e) => Close();

    // ================= Import / export =================

    async void Export_Click(object? sender, RoutedEventArgs e)
    {
        int ns = AppData.Sessions.Count, nc = AppData.Commands.Count;
        var pick = await Dialogs.Choices(Loc.T("Exp_Title"), Loc.T("Exp_Text"), this,
            (Loc.T("Exp_Sessions", ns), ns > 0, true),
            (Loc.T("Exp_Commands", nc), nc > 0, true),
            (Loc.T("Exp_Secrets"), Exchange.HasSavedSecrets(), false)); // never ticked by default
        if (pick == null) return;

        string? secretsPassword = null;
        if (pick[0] && pick[2])
        {
            secretsPassword = await AskNewExportPassword();
            if (secretsPassword == null) return;
        }

        var f = await StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
        {
            Title = Loc.T("Exp_Title"),
            SuggestedFileName = $"HortonSSH-export-{DateTime.Now:yyyy-MM-dd}.json",
            DefaultExtension = "json",
            ShowOverwritePrompt = true,
            FileTypeChoices = new[] { new Avalonia.Platform.Storage.FilePickerFileType("JSON") { Patterns = new[] { "*.json" } } }
        });
        var path = f?.TryGetLocalPath();
        if (path == null) return;

        try
        {
            var n = Exchange.Export(path, pick[0], pick[1], secretsPassword);
            var done = Loc.T("Exp_Done", n.Sessions, n.Commands, path);
            if (secretsPassword != null) done += "\n\n" + Loc.T("Exp_DoneSecrets", n.Secrets);
            await Dialogs.Message(Loc.T("Exp_Title"), done, this);
        }
        catch (Exception ex)
        {
            await Dialogs.Message(Loc.T("Exp_Title"), ex.Message, this);
        }
    }

    /// <summary>Asks the export password twice. Null if cancelled.</summary>
    async Task<string?> AskNewExportPassword()
    {
        while (true)
        {
            var a = await Dialogs.Prompt(Loc.T("Exp_Title"), Loc.T("Exp_SecretPw"), secret: true, owner: this);
            if (a == null) return null;
            if (a.Length < 8)
            {
                await Dialogs.Message(Loc.T("Exp_Title"), Loc.T("Exp_SecretShort"), this);
                continue;
            }
            var b = await Dialogs.Prompt(Loc.T("Exp_Title"), Loc.T("Exp_SecretPw2"), secret: true, owner: this);
            if (b == null) return null;
            if (a == b) return a;
            await Dialogs.Message(Loc.T("Exp_Title"), Loc.T("Exp_SecretMismatch"), this);
        }
    }

    async void ImportFile_Click(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = Loc.T("Imp_Title"),
            AllowMultiple = false,
            FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("JSON") { Patterns = new[] { "*.json" } },
                                     new Avalonia.Platform.Storage.FilePickerFileType("*") { Patterns = new[] { "*" } } }
        });
        var path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (path == null) return;

        Exchange.Preview p;
        try { p = Exchange.Read(path); }
        catch (Exception ex)
        {
            await Dialogs.Message(Loc.T("Imp_Title"), Loc.T("Imp_Bad", ex.Message), this);
            return;
        }

        if (p.NewSessions.Count == 0 && p.NewCommands.Count == 0)
        {
            await Dialogs.Message(Loc.T("Imp_Title"), Loc.T("Imp_Nothing", p.DupSessions, p.DupCommands), this);
            return;
        }

        var pick = await Dialogs.Choices(Loc.T("Imp_Title"), Loc.T("Imp_Text"), this,
            (Loc.T("Imp_Sessions", p.NewSessions.Count, p.DupSessions), p.NewSessions.Count > 0, true),
            (Loc.T("Imp_Commands", p.NewCommands.Count, p.DupCommands), p.NewCommands.Count > 0, true));
        if (pick == null) return;

        int ns = 0, nc = 0, secrets = 0;
        bool doSessions = pick[0];
        if (doSessions)
        {
            // A file from someone else may bring tunnels (a remote forward opens this PC's network to the
            // server) and startup commands (typed in at every login): show them before taking them over.
            var risky = p.NewSessions.Where(s => s.Tunnels.Count > 0 || !string.IsNullOrWhiteSpace(s.StartupCommand)).ToList();
            if (risky.Count > 0)
            {
                static string FirstLine(string s) { var l = s.Split('\n')[0].Trim(); return l.Length > 80 ? l[..80] + "…" : l; }
                var list = string.Join("\n", risky.Take(10).Select(s => "• " + s.Name
                    + string.Concat(s.Tunnels.Select(t => "\n     ⇄ " + t))
                    + (string.IsNullOrWhiteSpace(s.StartupCommand) ? "" : "\n     ▶ " + FirstLine(s.StartupCommand!))))
                    + (risky.Count > 10 ? "\n…" : "");
                var keep = await Dialogs.YesNoCancel(Loc.T("Imp_Title"), Loc.T("Imp_Risky", list), this, defaultNo: true);
                if (keep == null) doSessions = false;
                else if (keep == false)
                    foreach (var s in risky) { s.Tunnels = new(); s.StartupCommand = null; }
            }
        }
        if (doSessions)
        {
            // Saved passwords in the file: ask the export password (empty = import without them).
            if (p.EncryptedCount > 0 && Secrets.CanSave)
            {
                while (true)
                {
                    var r = await Dialogs.Prompt(Loc.T("Imp_Title"), Loc.T("Imp_SecretPw", p.EncryptedCount), secret: true, owner: this);
                    if (string.IsNullOrEmpty(r)) break;
                    var restored = await Task.Run(() => Exchange.UnlockSecrets(p, r));
                    if (restored != null) { secrets = restored.Value; break; }
                    await Dialogs.Message(Loc.T("Imp_Title"), Loc.T("Imp_SecretWrong"), this);
                }
            }

            await AskKeyPaths(p.NewSessions);
            AppData.Sessions.AddRange(p.NewSessions);
            AppData.SaveSessions();
            ns = p.NewSessions.Count;
            SessionFilter.Text = "";
            RefreshSessions();
        }
        if (pick[1])
        {
            AppData.Commands.AddRange(p.NewCommands);
            BuiltInCommands.Relocalize(AppData.Commands);
            AppData.SaveCommands();
            nc = p.NewCommands.Count;
            CommandFilter.Text = "";
            RefreshCommands();
        }
        var doneText = Loc.T("Imp_Done", ns, nc);
        if (secrets > 0) doneText += "\n\n" + Loc.T("Imp_DoneSecrets", secrets);
        await Dialogs.Message(Loc.T("Imp_Title"), doneText, this);
    }

    /// <summary>Key files are on the exporting computer: ask once per key where it is here.</summary>
    async Task AskKeyPaths(List<SessionEntry> sessions)
    {
        foreach (var g in sessions.Where(s => s.Auth == AuthKind.PrivateKey)
                                  .GroupBy(s => s.KeyPath ?? "", StringComparer.OrdinalIgnoreCase))
        {
            if (g.Key.Length > 0 && KeyFiles.Check(KeyFiles.Normalize(g.Key)).Kind is KeyFiles.Kind.Ok or KeyFiles.Kind.NeedsPassphrase)
                continue; // the same key is at the same place here
            var names = string.Join("\n", g.Take(8).Select(s => "• " + s.Name));
            var text = Loc.T("Key_Text", names);
            if (g.Key.Length > 0) text += "\n\n" + Loc.T("Key_Original", g.Key);
            if (!await Dialogs.Confirm(Loc.T("Key_Title"), text, owner: this)) continue;
            // Checked right away: a wrong file (e.g. the .pub half) is found now, not at the first login.
            while (await Dialogs.PickFile(Loc.T("Key_Title"), this) is { } picked)
            {
                var path = KeyFiles.Normalize(picked);
                var (kind, error) = KeyFiles.Check(path);
                if (kind is KeyFiles.Kind.Ok or KeyFiles.Kind.NeedsPassphrase)
                {
                    foreach (var s in g) s.KeyPath = path;
                    break;
                }
                if (!await Dialogs.Confirm(Loc.T("Key_Title"), Loc.T("Key_Invalid", path, error ?? ""), owner: this)) break;
            }
        }
    }

    async void ImportPutty_Click(object? sender, RoutedEventArgs e)
    {
        if (!OperatingSystem.IsWindows()) return;
        PuttyImporter.Result r;
        try { r = PuttyImporter.ReadAll(); }
        catch (Exception ex) { await Dialogs.Message("PuTTY", ex.Message, this); return; }
        await ImportSessions("PuTTY", r.Imported, r.Skipped);
    }

    /// <summary>
    /// First start (once): if the computer already has sessions in ~/.ssh/config or PuTTY, offer them.
    /// Silent when there is nothing to offer, or when the user already has saved sessions (an update).
    /// </summary>
    async Task OfferImportFirstTime()
    {
        AppData.Settings.ImportOfferAsked = true;
        AppData.SaveSettings();
        if (AppData.Sessions.Count > 0) return;

        try
        {
            var path = SshConfigImporter.DefaultPath;
            if (System.IO.File.Exists(path) && SshConfigImporter.Read(path) is { } ssh && ssh.Imported.Count > 0)
                await ImportSessions("ssh config", ssh.Imported, ssh.Skipped, Loc.T("Import_FirstFound", "~/.ssh/config"));
        }
        catch (Exception ex) { App.Log(ex); }

        if (!OperatingSystem.IsWindows()) return;
        try
        {
            if (PuttyImporter.ReadAll() is { } putty && putty.Imported.Count > 0)
                await ImportSessions("PuTTY", putty.Imported, putty.Skipped, Loc.T("Import_FirstFound", "PuTTY"));
        }
        catch (Exception ex) { App.Log(ex); }
    }

    async void ImportSshConfig_Click(object? sender, RoutedEventArgs e)
    {
        var path = SshConfigImporter.DefaultPath;
        if (!System.IO.File.Exists(path))
        {
            if (!await Dialogs.Confirm("ssh config", Loc.T("Imp_SshConfigNone", path), owner: this)) return;
            var picked = await Dialogs.PickFile("ssh config", this);
            if (picked == null) return;
            path = picked;
        }
        SshConfigImporter.Result r;
        try { r = SshConfigImporter.Read(path); }
        catch (Exception ex) { await Dialogs.Message("ssh config", ex.Message, this); return; }
        await ImportSessions("ssh config", r.Imported, r.Skipped);
    }

    /// <summary>Adds imported sessions: the ones already saved (same name and host) are skipped; their tunnels are taken over if they have none.</summary>
    async Task ImportSessions(string title, List<SessionEntry> imported, List<string> skippedNames, string? intro = null)
    {
        if (imported.Count == 0 && skippedNames.Count == 0)
        {
            await Dialogs.Message(title, Loc.T("Import_None"), this);
            return;
        }

        SessionEntry? Existing(SessionEntry n) => AppData.Sessions.FirstOrDefault(o =>
            o.Name.Equals(n.Name, StringComparison.CurrentCultureIgnoreCase) &&
            o.Host.Equals(n.Host, StringComparison.OrdinalIgnoreCase));
        var fresh = imported.Where(n => Existing(n) == null).ToList();
        int dup = imported.Count - fresh.Count;

        // A jump host that is already saved: point to the saved one.
        foreach (var n in fresh)
            if (n.JumpSessionId is Guid jid && imported.FirstOrDefault(x => x.Id == jid) is { } jump && Existing(jump) is { } saved)
                n.JumpSessionId = saved.Id;

        var tunnelUpdates = imported
            .Select(n => (New: n, Old: Existing(n)))
            .Where(x => x.Old != null && x.Old.Tunnels.Count == 0 && x.New.Tunnels.Count > 0)
            .ToList();

        var msg = Loc.T(title == "PuTTY" ? "Import_Confirm" : "Import_ConfirmSsh", fresh.Count, dup);
        if (tunnelUpdates.Count > 0) msg += "\n\n" + Loc.T("Import_TunnelsAdded", tunnelUpdates.Count);
        if (skippedNames.Count > 0) msg += "\n\n" + Loc.T("Import_Skipped") + "\n• " + string.Join("\n• ", skippedNames);
        if (intro != null) msg = intro + "\n\n" + msg;
        if (fresh.Count == 0 && tunnelUpdates.Count == 0)
        {
            await Dialogs.Message(title, msg, this);
            return;
        }
        if (!await Dialogs.Confirm(title, msg, owner: this)) return;

        foreach (var (n, o) in tunnelUpdates) o!.Tunnels = n.Tunnels;
        await AskKeyPaths(fresh);
        AppData.Sessions.AddRange(fresh);
        AppData.SaveSessions();
        SessionFilter.Text = "";
        RefreshSessions();
    }

    // ================= Tools =================

    async void KnownHosts_Click(object? sender, RoutedEventArgs e) => await KnownHostsDialog.Open(this);

    /// <summary>Tools > use the SSH agent / ~/.ssh keys automatically (asks once more when switched on).</summary>
    async void MiAutoKeys_Click(object? sender, RoutedEventArgs e)
    {
        var st = AppData.Settings;
        if (!st.AutoKeys && !await Dialogs.Confirm(Loc.T("Mn_AutoKeys"), Loc.T("AutoKeys_Confirm"), owner: this))
        {
            MiAutoKeys.IsChecked = false;
            return;
        }
        st.AutoKeys = !st.AutoKeys;
        MiAutoKeys.IsChecked = st.AutoKeys;
        AppData.SaveSettings();
    }

    /// <summary>Tools > ask before pasting several lines (on by default; per connection it can be switched off too).</summary>
    void MiPasteWarn_Click(object? sender, RoutedEventArgs e)
    {
        var st = AppData.Settings;
        st.PasteWarnMultiLine = !st.PasteWarnMultiLine;
        MiPasteWarn.IsChecked = st.PasteWarnMultiLine;
        AppData.SaveSettings();
    }

    /// <summary>Tools > VNC debug log on / off (says where the file is when switched on).</summary>
    async void MiVncLog_Click(object? sender, RoutedEventArgs e)
    {
        var st = AppData.Settings;
        st.VncDebugLog = !st.VncDebugLog;
        MiVncLog.IsChecked = st.VncDebugLog;
        AppData.SaveSettings();
        if (st.VncDebugLog) await Dialogs.Message(Loc.T("Mn_VncLog"), Loc.T("VncLog_On", HortonSSH.Terminal.VncLog.FilePath), this);
    }

    /// <summary>Tools > import ~/.ssh/known_hosts (another file can be chosen when there is none).</summary>
    async void KnownHostsImport_Click(object? sender, RoutedEventArgs e)
    {
        var path = KnownHostsImporter.DefaultPath;
        if (!System.IO.File.Exists(path))
        {
            if (!await Dialogs.Confirm("known_hosts", Loc.T("Kh_ImportNone", path), owner: this)) return;
            var picked = await Dialogs.PickFile("known_hosts", this);
            if (picked == null) return;
            path = picked;
        }
        try
        {
            var r = KnownHostsImporter.Import(path);
            await Dialogs.Message("known_hosts", Loc.T("Kh_ImportDone", r.Added, r.Same, r.Different, r.Hashed, r.Skipped), this);
        }
        catch (Exception ex) { await Dialogs.Message("known_hosts", ex.Message, this); }
    }

    bool _restartAfterClose;

    /// <summary>
    /// Tools > Data folder location: another folder (e.g. a synced or network folder), or back to the default.
    /// The move itself is done at the next start, before anything is loaded (Storage.ScheduleMove).
    /// </summary>
    async void DataLocation_Click(object? sender, RoutedEventArgs e)
    {
        var title = Loc.T("DataLoc_Title");
        if (Storage.IsPortable) { await Dialogs.Message(title, Loc.T("DataLoc_Portable", Storage.DataDir), this); return; }

        string? target;
        if (Storage.SamePath(Storage.DataDir, Storage.DefaultDataDir))
        {
            if (!await Dialogs.Confirm(title, Loc.T("DataLoc_Intro", Storage.DataDir), owner: this)) return;
            target = await Dialogs.PickFolder(Loc.T("DataLoc_Pick"), this);
        }
        else
        {
            // Now elsewhere: another folder (Yes), or back to the default one (No)
            var r = await Dialogs.YesNoCancel(title, Loc.T("DataLoc_IntroCustom", Storage.DataDir, Storage.DefaultDataDir), this);
            if (r == null) return;
            target = r.Value ? await Dialogs.PickFolder(Loc.T("DataLoc_Pick"), this) : Storage.DefaultDataDir;
        }
        if (string.IsNullOrEmpty(target) || Storage.SamePath(target, Storage.DataDir)) return;
        if (Storage.Nested(target, Storage.DataDir)) { await Dialogs.Message(title, Loc.T("DataLoc_Nested"), this); return; }

        // Can we write there? (read-only share, no rights)
        try
        {
            System.IO.Directory.CreateDirectory(target);
            var probe = System.IO.Path.Combine(target, ".horton-write-test");
            System.IO.File.WriteAllText(probe, "");
            System.IO.File.Delete(probe);
        }
        catch (Exception ex) { await Dialogs.Message(title, Loc.T("DataLoc_NotWritable", target, ex.Message), this); return; }

        bool copy = true;
        if (Storage.HasData(target))
        {
            // Yes: use the data already there (e.g. the other computer's); No: overwrite it with the current data
            var r = await Dialogs.YesNoCancel(title, Loc.T("DataLoc_HasData", target), this);
            if (r == null) return;
            copy = !r.Value;
        }
        Storage.ScheduleMove(target, copy);
        await Dialogs.Message(title, Loc.T("DataLoc_Restart", target), this);
        _restartAfterClose = true;
        _closeConfirmed = false;
        Close();
    }

    async void Backup_Click(object? sender, RoutedEventArgs e)
    {
        if (!await BackupDialog.Open(this)) return;
        // A restore is pending: it is applied at start. Restart now (the exit question still protects open connections).
        await Dialogs.Message(AppInfo.Name, Loc.T("Bk_Restart"), this);
        _restartAfterClose = true;
        _closeConfirmed = false;
        Close();
    }

    /// <summary>
    /// First start (once): choose a layout. A different one than the running one needs a restart,
    /// done right away (nothing is open yet). Returns true when restarting.
    /// </summary>
    async Task<bool> AskLayoutFirstTime()
    {
        var id = await LayoutPicker.Ask(this);
        var st = AppData.Settings;
        st.LayoutAsked = true;
        if (id != null) st.Layout = id;
        AppData.SaveSettings();
        BuildLayoutMenu();
        if (id == null || id == _layout.Id) return false;
        _restartAfterClose = true;
        _closeConfirmed = true;
        Close();
        return true;
    }

    /// <summary>First start with backups: ask where to save them. No choice = the default folder.</summary>
    async Task AskBackupFolderFirstTime()
    {
        var st = AppData.Settings;
        if (await Dialogs.Confirm(Loc.T("Bk_Title"), Loc.T("Bk_FirstAsk", Backup.DefaultFolder), warning: true, owner: this))
        {
            var f = await Dialogs.PickFolder(Loc.T("Bk_Folder"), this);
            if (f != null) st.BackupFolder = f;
        }
        st.BackupFolderAsked = true;
        AppData.SaveSettings();
    }

    // ================= Updates =================

    Updater.Release? _update;
    bool _updating;

    async void UpdCheck_Click(object? sender, RoutedEventArgs e) => await CheckUpdatesAsync(manual: true);

    void MiUpdAuto_Click(object? sender, RoutedEventArgs e)
    {
        AppData.Settings.UpdateCheck = !(AppData.Settings.UpdateCheck && AppData.Settings.UpdateCheckAsked);
        AppData.Settings.UpdateCheckAsked = true;
        AppData.SaveSettings();
        MiUpdAuto.IsChecked = AppData.Settings.UpdateCheck;
    }

    /// <summary>
    /// The only time the program contacts anything the user did not choose: ask first (privacy).
    /// No answer (closing the box) = No.
    /// </summary>
    async Task AskUpdateCheckFirstTime()
    {
        var yes = await Dialogs.Confirm(AppInfo.Name, Loc.T("Upd_FirstAsk"), warning: true, owner: this);
        var st = AppData.Settings;
        st.UpdateCheck = yes;
        st.UpdateCheckAsked = true;
        AppData.SaveSettings();
        MiUpdAuto.IsChecked = yes;
    }

    /// <summary>Automatic check: silent on errors and when there is nothing new. Manual: always answers.</summary>
    async Task CheckUpdatesAsync(bool manual)
    {
        if (_updating) return;
        Updater.Release? r;
        try { r = await Updater.GetLatestAsync(); }
        catch (Exception ex)
        {
            if (manual) await Dialogs.Message(AppInfo.Name, Loc.T("Upd_CheckFailed", ex.Message), this);
            return;
        }
        AppData.Settings.LastUpdateCheck = DateTime.Now;
        AppData.SaveSettings();

        if (r == null || !Updater.IsNewer(r))
        {
            if (manual) await Dialogs.Message(AppInfo.Name, Loc.T("Upd_UpToDate", Updater.Current.ToString(3)), this);
            return;
        }
        if (!manual && AppData.Settings.SkippedVersion == r.Version.ToString(3)) return;
        ShowUpdate(r);
    }

    void ShowUpdate(Updater.Release r)
    {
        _update = r;
        UpdText.Text = Loc.T("Upd_Available", r.Version.ToString(3), Updater.Current.ToString(3));
        // One-click update only on Windows; elsewhere the download page opens.
        UpdInstallBtn.IsVisible = OperatingSystem.IsWindows();
        UpdPageBtn.Content = Loc.T(OperatingSystem.IsWindows() ? "Upd_WhatsNew" : "Upd_OpenPage");
        UpdButtons.IsEnabled = true;
        UpdBanner.IsVisible = true;
    }

    /// <summary>Help > Manual: the manual on GitHub, in the interface's language.</summary>
    void Manual_Click(object? sender, RoutedEventArgs e) =>
        Updater.OpenPage($"https://github.com/{Updater.Repo}/blob/main/docs/manual/{(Loc.Current == "hu" ? "hu" : "en")}/README.md");

    void UpdWhatsNew_Click(object? sender, RoutedEventArgs e) => Updater.OpenPage(_update?.PageUrl ?? Updater.ReleasesPage);

    void UpdLater_Click(object? sender, RoutedEventArgs e) => UpdBanner.IsVisible = false;

    void UpdSkip_Click(object? sender, RoutedEventArgs e)
    {
        if (_update != null)
        {
            AppData.Settings.SkippedVersion = _update.Version.ToString(3);
            AppData.SaveSettings();
        }
        UpdBanner.IsVisible = false;
    }

    async void UpdInstall_Click(object? sender, RoutedEventArgs e)
    {
        if (_update is not { } r || _updating || !OperatingSystem.IsWindows()) return;
        _updating = true;
        UpdButtons.IsEnabled = false;
        try
        {
            var progress = new Progress<int>(p => UpdText.Text = Loc.T("Upd_Downloading", r.Version.ToString(3), p));
            UpdText.Text = Loc.T("Upd_Downloading", r.Version.ToString(3), 0);
            await Updater.InstallAsync(r, progress);
        }
        catch (Exception ex)
        {
            _updating = false;
            UpdButtons.IsEnabled = true;
            UpdText.Text = Loc.T("Upd_Available", r.Version.ToString(3), Updater.Current.ToString(3));
            await Dialogs.Message(AppInfo.Name, Loc.T("Upd_Failed", ex.Message), this);
            Updater.OpenPage(r.PageUrl);
            return;
        }

        // The new exe is in place. Restart (the exit question still protects open connections).
        UpdText.Text = Loc.T("Upd_Ready", r.Version.ToString(3));
        await Dialogs.Message(AppInfo.Name, Loc.T("Upd_Restart", r.Version.ToString(3)), this);
        _restartAfterClose = true;
        _closeConfirmed = false;
        Close();
    }

    // ================= Window =================

    bool _closeConfirmed;

    async void MainWindow_Closing(object? sender, WindowClosingEventArgs e)
    {
        var open = TabParts().Select(p => p.View).ToList();
        int connected = open.Count(v => v.State == TabState.Connected);
        if (connected > 0 && !_closeConfirmed)
        {
            e.Cancel = true;
            if (!await Dialogs.Confirm(AppInfo.Name, Loc.T("Confirm_Exit", connected), owner: this))
            {
                _restartAfterClose = false; // the restore / update waits for the next start
                return;
            }
            _closeConfirmed = true;
            Close();
            return;
        }

        var st = AppData.Settings;
        st.WindowMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            st.WindowWidth = Width;
            st.WindowHeight = Height;
        }
        st.LeftPanelWidth = _layout.LeftWidth;
        st.RightPanelWidth = _layout.RightWidth;
        try { AppData.SaveSettings(); } catch { }
        try { Backup.OnExit(); } catch { }

        foreach (var v in open) v.Dispose();
        TermHost.Children.Clear(); // the web views shut down their browser processes cleanly
        if (_restartAfterClose && Environment.ProcessPath is { } exe)
            try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true }); } catch { }
    }
}
