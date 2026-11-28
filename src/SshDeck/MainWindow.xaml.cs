using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using SshDeck.Models;
using SshDeck.Services;
using SshDeck.Terminal;
using SshDeck.Views;

namespace SshDeck;

public partial class MainWindow : Window
{

    public MainWindow()
    {
        InitializeComponent();

        var st = AppData.Settings;
        Width = st.WindowWidth;
        Height = st.WindowHeight;
        if (st.WindowMaximized) WindowState = WindowState.Maximized;
        LeftCol.Width = new GridLength(st.LeftPanelWidth);
        RightCol.Width = new GridLength(st.RightPanelWidth);

        BuildThemeMenu();
        BuildLangMenu();

        var v = typeof(MainWindow).Assembly.GetName().Version;
        Title = $"{AppInfo.Name} {v?.Major}.{v?.Minor}.{v?.Build}";

        RefreshSessions();
        CmdOnlyActive.IsChecked = AppData.Settings.CommandsOnlyActive;
        QuickBox.ItemsSource = AppData.Settings.QuickHistory.ToList();
        RefreshCommands();
        Closing += MainWindow_Closing;
        MiUpdAuto.IsChecked = AppData.Settings.UpdateCheck && AppData.Settings.UpdateCheckAsked;
        Loaded += async (_, _) =>
        {
            if (!AppData.Settings.BackupFolderAsked) AskBackupFolderFirstTime();
            if (!AppData.Settings.UpdateCheckAsked) AskUpdateCheckFirstTime();
            if (Updater.AutoCheckDue) await CheckUpdatesAsync(manual: false);
        };
    }

    // ================= Sessions (left) =================

    void RefreshSessions()
    {
        var filter = SessionFilter.Text.Trim();
        var collapsed = SessionTree.Items.OfType<TreeViewItem>()
            .Where(i => !i.IsExpanded).Select(i => i.Tag as string).ToHashSet();

        SessionTree.Items.Clear();

        TreeViewItem MakeItem(SessionEntry s) => new()
        {
            Header = SessionHeader(s),
            Tag = s,
            ToolTip = s.Address
                      + JumpTip(s)
                      + string.Concat(s.Tunnels.Select(t => "\n⇄ " + t))
                      + (s.Notes != null ? "\n" + s.Notes : "")
        };

        // Shortcut groups on top (not while filtering, to avoid double hits)
        void AddShortcutGroup(string tag, string title, IEnumerable<SessionEntry> items)
        {
            var l = items.ToList();
            if (l.Count == 0) return;
            var gi = new TreeViewItem
            {
                Header = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold },
                Tag = tag,
                IsExpanded = !collapsed.Contains(tag)
            };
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
            ItemsControl parent = SessionTree;
            if (g.Key.Length > 0)
            {
                var gi = new TreeViewItem
                {
                    Header = new TextBlock { Text = "📁 " + g.Key, FontWeight = FontWeights.SemiBold },
                    Tag = g.Key,
                    IsExpanded = filter.Length > 0 || !collapsed.Contains(g.Key)
                };
                SessionTree.Items.Add(gi);
                parent = gi;
            }
            foreach (var s in g)
                parent.Items.Add(MakeItem(s));
        }
    }

    SessionEntry? SelectedSession => (SessionTree.SelectedItem as TreeViewItem)?.Tag as SessionEntry;

    void SessionFilter_TextChanged(object sender, TextChangedEventArgs e) => RefreshSessions();

    void SessionTree_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject)?.Tag is SessionEntry s)
        {
            e.Handled = true;
            OpenTab(s);
        }
    }

    void SessionTree_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && SelectedSession is { } s) { e.Handled = true; OpenTab(s); }
        else if (e.Key == Key.Delete && SelectedSession != null) { e.Handled = true; SessionDelete_Click(sender, e); }
        else if (e.Key == Key.F2 && SelectedSession != null) { e.Handled = true; SessionEdit_Click(sender, e); }
    }

    void SessionMenu_Opened(object sender, RoutedEventArgs e)
    {
        bool has = SelectedSession != null;
        foreach (var mi in SessionMenu.Items.OfType<MenuItem>().Take(5)) mi.IsEnabled = has;
        MiFavorite.IsChecked = SelectedSession?.Favorite == true;
    }

    void SessionFavorite_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedSession is not { } s) return;
        s.Favorite = !s.Favorite;
        AppData.SaveSessions();
        RefreshSessions();
    }

    void SessionConnect_Click(object sender, RoutedEventArgs e) { if (SelectedSession is { } s) OpenTab(s); }

    void NewSession_Click(object sender, RoutedEventArgs e)
    {
        var entry = new SessionEntry();
        if (SessionTree.SelectedItem is TreeViewItem { Tag: string g }) entry.Group = g;
        else if (SelectedSession is { } cur) entry.Group = cur.Group;

        var d = new SessionDialog(entry) { Owner = this };
        if (d.ShowDialog() != true) return;
        AppData.Sessions.Add(d.Result);
        AppData.SaveSessions();
        RefreshSessions();
    }

    void SessionEdit_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedSession is not { } s) return;
        var d = new SessionDialog(s) { Owner = this };
        if (d.ShowDialog() != true) return;
        var i = AppData.Sessions.FindIndex(x => x.Id == s.Id);
        if (i >= 0) AppData.Sessions[i] = d.Result;
        AppData.SaveSessions();
        RefreshSessions();
    }

    void SessionDuplicate_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedSession is not { } s) return;
        var copy = s.Clone();
        copy.Id = Guid.NewGuid();
        copy.LastUsed = null;
        copy.Favorite = false;
        copy.Name = s.Name + " " + Loc.T("Copy_Suffix");
        var d = new SessionDialog(copy) { Owner = this };
        if (d.ShowDialog() != true) return;
        AppData.Sessions.Add(d.Result);
        AppData.SaveSessions();
        RefreshSessions();
    }

    void SessionDelete_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedSession is not { } s) return;
        if (MessageBox.Show(this, Loc.T("Confirm_DeleteSession", s.Name), AppInfo.Name,
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        AppData.Sessions.RemoveAll(x => x.Id == s.Id);
        AppData.SaveSessions();
        RefreshSessions();
    }

    void ImportPutty_Click(object sender, RoutedEventArgs e)
    {
        PuttyImporter.Result r;
        try { r = PuttyImporter.ReadAll(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "PuTTY"); return; }

        if (r.Imported.Count == 0 && r.Skipped.Count == 0)
        {
            MessageBox.Show(this, Loc.T("Import_None"), "PuTTY", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Skip sessions that already exist with the same name+host (re-import is safe).
        SessionEntry? Existing(SessionEntry n) => AppData.Sessions.FirstOrDefault(o =>
            o.Name.Equals(n.Name, StringComparison.CurrentCultureIgnoreCase) &&
            o.Host.Equals(n.Host, StringComparison.OrdinalIgnoreCase));
        var fresh = r.Imported.Where(n => Existing(n) == null).ToList();
        int dup = r.Imported.Count - fresh.Count;

        // Sessions imported earlier: take over the PuTTY tunnels if they have none yet.
        var tunnelUpdates = r.Imported
            .Select(n => (New: n, Old: Existing(n)))
            .Where(x => x.Old != null && x.Old.Tunnels.Count == 0 && x.New.Tunnels.Count > 0)
            .ToList();

        var msg = Loc.T("Import_Confirm", fresh.Count, dup);
        if (tunnelUpdates.Count > 0) msg += "\n\n" + Loc.T("Import_TunnelsAdded", tunnelUpdates.Count);
        if (r.Skipped.Count > 0) msg += "\n\n" + Loc.T("Import_Skipped") + "\n• " + string.Join("\n• ", r.Skipped);
        if (fresh.Count == 0 && tunnelUpdates.Count == 0)
        {
            MessageBox.Show(this, msg, "PuTTY", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show(this, msg, "PuTTY", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;

        foreach (var (n, o) in tunnelUpdates) o!.Tunnels = n.Tunnels;
        AppData.Sessions.AddRange(fresh);
        AppData.SaveSessions();
        SessionFilter.Text = "";
        RefreshSessions();
    }

    static string JumpTip(SessionEntry s)
    {
        if (s.JumpSessionId is not Guid id) return "";
        var j = AppData.Sessions.FirstOrDefault(x => x.Id == id);
        return "\n" + Loc.T("Jump_Tip", j?.Name ?? "?");
    }

    // ================= Quick connect =================

    void QuickBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; DoQuickConnect(); }
    }

    void QuickConnect_Click(object sender, RoutedEventArgs e) => DoQuickConnect();

    void DoQuickConnect()
    {
        var text = QuickBox.Text.Trim();
        if (text.Length == 0) { QuickBox.Focus(); return; }
        var s = QuickConnect.Parse(text);
        if (s == null)
        {
            MessageBox.Show(this, Loc.T("Quick_Bad", text), AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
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

    // ================= Export / import =================

    void Export_Click(object sender, RoutedEventArgs e)
    {
        int ns = AppData.Sessions.Count, nc = AppData.Commands.Count;
        var pick = ChoiceDialog.AskEx(this, Loc.T("Exp_Title"), Loc.T("Exp_Text"),
            (Loc.T("Exp_Sessions", ns), ns > 0, true),
            (Loc.T("Exp_Commands", nc), nc > 0, true),
            (Loc.T("Exp_Secrets"), Exchange.HasSavedSecrets(), false)); // never ticked by default
        if (pick == null) return;

        string? secretsPassword = null;
        if (pick[0] && pick[2])
        {
            secretsPassword = AskNewExportPassword();
            if (secretsPassword == null) return;
        }

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc.T("Exp_Title"),
            Filter = Loc.T("File_Filter"),
            FileName = $"HortonSSH-export-{DateTime.Now:yyyy-MM-dd}.json",
            DefaultExt = ".json",
            AddExtension = true
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            (int Sessions, int Commands, int Secrets) n;
            try { n = Exchange.Export(dlg.FileName, pick[0], pick[1], secretsPassword); }
            finally { Mouse.OverrideCursor = null; }
            var done = Loc.T("Exp_Done", n.Sessions, n.Commands, dlg.FileName);
            if (secretsPassword != null) done += "\n\n" + Loc.T("Exp_DoneSecrets", n.Secrets);
            MessageBox.Show(this, done, Loc.T("Exp_Title"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, Loc.T("Exp_Title"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>Asks the export password twice. Null if cancelled.</summary>
    string? AskNewExportPassword()
    {
        while (true)
        {
            var a = PromptDialog.Ask(this, Loc.T("Exp_Title"), Loc.T("Exp_SecretPw"), secret: true);
            if (a == null) return null;
            if (a.Value.Value.Length < 8)
            {
                MessageBox.Show(this, Loc.T("Exp_SecretShort"), Loc.T("Exp_Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                continue;
            }
            var b = PromptDialog.Ask(this, Loc.T("Exp_Title"), Loc.T("Exp_SecretPw2"), secret: true);
            if (b == null) return null;
            if (a.Value.Value == b.Value.Value) return a.Value.Value;
            MessageBox.Show(this, Loc.T("Exp_SecretMismatch"), Loc.T("Exp_Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void ImportFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = Loc.T("Imp_Title"), Filter = Loc.T("File_Filter") };
        if (dlg.ShowDialog(this) != true) return;

        Exchange.Preview p;
        try { p = Exchange.Read(dlg.FileName); }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.T("Imp_Bad", ex.Message), Loc.T("Imp_Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (p.NewSessions.Count == 0 && p.NewCommands.Count == 0)
        {
            MessageBox.Show(this, Loc.T("Imp_Nothing", p.DupSessions, p.DupCommands), Loc.T("Imp_Title"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var pick = ChoiceDialog.Ask(this, Loc.T("Imp_Title"), Loc.T("Imp_Text"),
            (Loc.T("Imp_Sessions", p.NewSessions.Count, p.DupSessions), p.NewSessions.Count > 0),
            (Loc.T("Imp_Commands", p.NewCommands.Count, p.DupCommands), p.NewCommands.Count > 0));
        if (pick == null) return;

        int ns = 0, nc = 0, secrets = 0;
        if (pick[0])
        {
            // Saved passwords in the file: ask the export password (empty = import without them).
            if (p.EncryptedCount > 0)
            {
                while (true)
                {
                    var r = PromptDialog.Ask(this, Loc.T("Imp_Title"), Loc.T("Imp_SecretPw", p.EncryptedCount), secret: true);
                    if (r == null || r.Value.Value.Length == 0) break;
                    Mouse.OverrideCursor = Cursors.Wait;
                    int? restored;
                    try { restored = Exchange.UnlockSecrets(p, r.Value.Value); }
                    finally { Mouse.OverrideCursor = null; }
                    if (restored != null) { secrets = restored.Value; break; }
                    MessageBox.Show(this, Loc.T("Imp_SecretWrong"), Loc.T("Imp_Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }

            // Key files are on the exporting computer: ask once per key where it is here.
            foreach (var g in p.NewSessions.Where(s => s.Auth == AuthKind.PrivateKey)
                                           .GroupBy(s => s.KeyPath ?? "", StringComparer.OrdinalIgnoreCase))
            {
                var path = KeyPathDialog.Ask(this, g.Select(s => s.Name).ToList(), g.Key.Length > 0 ? g.Key : null);
                if (path != null)
                    foreach (var s in g) s.KeyPath = path;
            }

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
        MessageBox.Show(this, doneText, Loc.T("Imp_Title"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // ================= Tabs (center) =================

    async void OpenTab(SessionEntry s)
    {
        if (AppData.Sessions.FirstOrDefault(x => x.Id == s.Id) is { } stored)
        {
            stored.LastUsed = DateTime.Now;
            AppData.SaveSessions();
            // later: OpenTab is often called from a click in the list itself
            _ = Dispatcher.InvokeAsync(RefreshSessions, System.Windows.Threading.DispatcherPriority.Background);
        }

        var view = new TerminalView(s);
        var dot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 6, 0), Fill = Brushes.Orange, VerticalAlignment = VerticalAlignment.Center };
        var close = new Button
        {
            Content = "✕", FontSize = 10, Padding = new Thickness(3, 0, 3, 0), Margin = new Thickness(8, 0, 0, 0),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center
        };
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        // Broadcast checkbox: visible only while broadcast is on. New tabs start unticked on purpose.
        var bc = new CheckBox
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
            Visibility = _broadcast ? Visibility.Visible : Visibility.Collapsed,
            ToolTip = Loc.T("Bc_TabTip")
        };
        bc.Checked += (_, _) => { view.InBroadcast = true; UpdateBroadcastUi(); };
        bc.Unchecked += (_, _) => { view.InBroadcast = false; UpdateBroadcastUi(); };
        // Color mark (e.g. red = production), from the session.
        var colorBar = new Border { Width = 4, Height = 16, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        void ApplyColor()
        {
            var colorBrush = TabColors.Brush(view.Session.TabColor);
            colorBar.Visibility = colorBrush == null ? Visibility.Collapsed : Visibility.Visible;
            colorBar.Background = colorBrush;
        }
        ApplyColor();
        var title = new TextBlock { Text = s.Name, VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(colorBar);
        header.Children.Add(bc);
        header.Children.Add(dot);
        header.Children.Add(title);
        header.Children.Add(close);

        var tab = new TabItem { Header = header, Content = view, ToolTip = s.Address, Tag = bc };
        _tabColorRefresh[tab] = ApplyColor;

        // Rename (double click on the tab, or the menu): only this tab, the saved session keeps its name.
        void RenameTab()
        {
            var r = PromptDialog.Ask(this, Loc.T("Tab_Rename"), Loc.T("Tab_RenamePrompt"), initial: title.Text);
            if (r == null) return;
            var newName = r.Value.Value.Trim();
            title.Text = newName.Length > 0 ? newName : view.Session.Name;
        }
        header.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) { RenameTab(); e.Handled = true; } };

        // Drag the tab header to reorder
        Point? dragStart = null;
        header.PreviewMouseLeftButtonDown += (_, e) => dragStart = e.GetPosition(this);
        header.PreviewMouseLeftButtonUp += (_, _) => dragStart = null;
        header.PreviewMouseMove += (_, e) =>
        {
            if (dragStart is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
            var d = e.GetPosition(this) - start;
            if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            dragStart = null;
            DragDrop.DoDragDrop(tab, new DataObject(typeof(TabItem), tab), DragDropEffects.Move);
        };
        tab.AllowDrop = true;
        tab.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(typeof(TabItem)) ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true; };
        tab.Drop += (_, e) =>
        {
            if (e.Data.GetData(typeof(TabItem)) is TabItem src && !ReferenceEquals(src, tab))
                MoveTab(src, Tabs.Items.IndexOf(tab));
            e.Handled = true;
        };
        view.UserInput += MirrorInput;
        view.Shortcut += HandleShortcut;
        view.PaneCreated += pane => pane.Shortcut += HandleShortcut;
        view.FocusedPaneChanged += () =>
        {
            if (ReferenceEquals(Tabs.SelectedItem, tab) && CmdOnlyActive.IsChecked == true) RefreshCommands();
        };
        view.BroadcastToggleRequested += () => SetBroadcast(!_broadcast);
        close.Click += (_, _) => CloseTab(tab);
        header.MouseUp += (_, e) => { if (e.ChangedButton == MouseButton.Middle) CloseTab(tab); };

        var ctx = new ContextMenu();
        var miRe = new MenuItem { Header = Loc.T("Menu_Reconnect"), InputGestureText = "Ctrl+Shift+R" };
        miRe.Click += (_, _) => view.Reconnect();
        var miDup = new MenuItem { Header = Loc.T("Menu_DuplicateTab"), InputGestureText = "Ctrl+Shift+D" };
        miDup.Click += (_, _) => OpenTab(view.Session);
        var miClose = new MenuItem { Header = Loc.T("Menu_CloseTab"), InputGestureText = "Ctrl+Shift+W" };
        miClose.Click += (_, _) => CloseTab(tab);
        var miFiles = new MenuItem { Header = Loc.T("Menu_Files"), InputGestureText = "Ctrl+Shift+E" };
        miFiles.Click += (_, _) => { Tabs.SelectedItem = tab; view.ToggleFiles(); };
        var miSearch = new MenuItem { Header = Loc.T("Menu_Search"), InputGestureText = "Ctrl+Shift+F" };
        miSearch.Click += (_, _) => { Tabs.SelectedItem = tab; view.OpenSearch(); };
        var miLog = new MenuItem { Header = Loc.T("Menu_Log"), IsCheckable = true };
        miLog.Click += (_, _) => { if (view.IsLogging) view.StopLog(); else view.StartLog(); };
        var miLogDir = new MenuItem { Header = Loc.T("Menu_LogFolder") };
        miLogDir.Click += (_, _) =>
        {
            System.IO.Directory.CreateDirectory(TerminalView.LogFolder);
            Process.Start(new ProcessStartInfo("explorer.exe", TerminalView.LogFolder) { UseShellExecute = true });
        };
        var miRename = new MenuItem { Header = Loc.T("Tab_Rename") + "…" };
        miRename.Click += (_, _) => RenameTab();
        var miColor = new MenuItem { Header = Loc.T("Tab_Color") };
        foreach (var (hex, key) in TabColors.All)
        {
            var h = hex;
            var item = new MenuItem { Header = Loc.T(key), IsCheckable = true };
            if (TabColors.Brush(hex) is { } swatch)
                item.Icon = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(2), Background = swatch };
            item.Click += (_, _) => SetSessionColor(view.Session, h);
            miColor.Items.Add(item);
        }
        miColor.SubmenuOpened += (_, _) =>
        {
            int i = 0;
            foreach (MenuItem it in miColor.Items) it.IsChecked = string.Equals(TabColors.All[i++].Hex, view.Session.TabColor, StringComparison.OrdinalIgnoreCase);
        };
        var miLeft = new MenuItem { Header = Loc.T("Tab_MoveLeft"), InputGestureText = "Ctrl+Shift+PageUp" };
        miLeft.Click += (_, _) => MoveTab(tab, Tabs.Items.IndexOf(tab) - 1);
        var miRight = new MenuItem { Header = Loc.T("Tab_MoveRight"), InputGestureText = "Ctrl+Shift+PageDown" };
        miRight.Click += (_, _) => MoveTab(tab, Tabs.Items.IndexOf(tab) + 1);
        var miSplitR = new MenuItem { Header = Loc.T("Split_Right"), InputGestureText = "Ctrl+Shift+S" };
        miSplitR.Click += (_, _) => view.Split(view.Session, vertical: false);
        var miSplitD = new MenuItem { Header = Loc.T("Split_Down") };
        miSplitD.Click += (_, _) => view.Split(view.Session, vertical: true);
        var miSplitOther = new MenuItem { Header = Loc.T("Split_Other") };
        miSplitOther.Items.Add(new MenuItem()); // placeholder so the submenu arrow shows
        miSplitOther.SubmenuOpened += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, miSplitOther)) return;
            miSplitOther.Items.Clear();
            foreach (var other in AppData.Sessions.OrderBy(x => x.Group, StringComparer.CurrentCultureIgnoreCase)
                                                  .ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var o = other;
                var mi = new MenuItem { Header = (o.IsSerial ? "🔌 " : "🖥 ") + o.Name + (o.Group.Length > 0 ? $"   ({o.Group})" : "") };
                mi.Click += (_, _) => view.Split(o, vertical: false);
                miSplitOther.Items.Add(mi);
            }
        };
        var miSplitClose = new MenuItem { Header = Loc.T("Split_Close") };
        miSplitClose.Click += (_, _) => view.CloseSplit(ask: true);
        ctx.Items.Add(miRename); ctx.Items.Add(miColor); ctx.Items.Add(miLeft); ctx.Items.Add(miRight);
        ctx.Items.Add(new Separator());
        ctx.Items.Add(miSplitR); ctx.Items.Add(miSplitD); ctx.Items.Add(miSplitOther); ctx.Items.Add(miSplitClose);
        ctx.Items.Add(new Separator());
        ctx.Items.Add(miRe); ctx.Items.Add(miDup); ctx.Items.Add(miFiles); ctx.Items.Add(miSearch);
        var miSave = new MenuItem { Header = Loc.T("Menu_SaveSession") };
        miSave.Click += (_, _) =>
        {
            var d = new SessionDialog(view.Session.Clone()) { Owner = this }; // same Id: the menu item hides afterwards
            if (d.ShowDialog() != true) return;
            AppData.Sessions.Add(d.Result);
            AppData.SaveSessions();
            RefreshSessions();
        };
        ctx.Items.Add(miSave);
        var miBreak = new MenuItem { Header = Loc.T("Menu_Break"), Visibility = s.IsSerial ? Visibility.Visible : Visibility.Collapsed };
        miBreak.Click += (_, _) => view.SendBreak();
        ctx.Items.Add(miBreak);
        ctx.Items.Add(new Separator()); ctx.Items.Add(miLog); ctx.Items.Add(miLogDir);
        ctx.Items.Add(new Separator()); ctx.Items.Add(miClose);
        ctx.Opened += (_, _) =>
        {
            bool split = view.Pane != null;
            miSplitR.IsEnabled = miSplitD.IsEnabled = miSplitOther.IsEnabled = !split;
            miSplitClose.Visibility = split ? Visibility.Visible : Visibility.Collapsed;
            miRe.IsEnabled = view.State == TabState.Disconnected;
            miBreak.IsEnabled = view.State == TabState.Connected;
            miSave.Visibility = AppData.Sessions.Any(x => x.Id == view.Session.Id) ? Visibility.Collapsed : Visibility.Visible;
            miFiles.IsEnabled = !view.Session.IsSerial;
            miLog.IsChecked = view.IsLogging;
        };
        header.ContextMenu = ctx;

        view.StateChanged += () =>
        {
            dot.Fill = view.State switch
            {
                TabState.Connected => Brushes.LimeGreen,
                TabState.Connecting => Brushes.Orange,
                _ => Brushes.IndianRed
            };
            UpdateBroadcastUi();
        };

        Tabs.Items.Add(tab);
        Tabs.SelectedItem = tab;
        UpdateEmptyHint();

        try
        {
            await view.InitAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.T("Err_WebView2") + "\n\n" + ex.Message, AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            CloseTab(tab);
        }
    }

    void CloseTab(TabItem tab)
    {
        if (tab.Content is TerminalView v)
        {
            if (v.State == TabState.Connected &&
                MessageBox.Show(this, Loc.T("Confirm_CloseTab", v.Session.Name), AppInfo.Name,
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes)
                return;
            v.Dispose();
        }
        Tabs.Items.Remove(tab);
        _tabColorRefresh.Remove(tab);
        UpdateEmptyHint();
        UpdateBroadcastUi();
    }

    void UpdateEmptyHint()
    {
        bool any = Tabs.Items.Count > 0;
        Tabs.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        EmptyHint.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
    }

    // ================= Broadcast (typing into several tabs) =================

    bool _broadcast;
    static readonly Brush BroadcastTabBrush = FrozenBrush(Color.FromArgb(0x60, 0xD3, 0x54, 0x00));

    static Brush FrozenBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze(); // usable from any thread
        return b;
    }

    IEnumerable<(TabItem Tab, TerminalView View, CheckBox Box)> TabParts() =>
        Tabs.Items.OfType<TabItem>()
            .Where(t => t.Content is TerminalView && t.Tag is CheckBox)
            .Select(t => (t, (TerminalView)t.Content, (CheckBox)t.Tag));

    void BcToggle_Click(object sender, RoutedEventArgs e) => SetBroadcast(BcToggle.IsChecked == true);
    void BcOff_Click(object sender, RoutedEventArgs e) => SetBroadcast(false);

    void SetBroadcast(bool on)
    {
        _broadcast = on;
        BcToggle.IsChecked = on;
        MiBroadcast.IsChecked = on;
        foreach (var (_, view, box) in TabParts())
        {
            box.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            // Switching on: every connected tab takes part (untick the ones you do not want).
            // Switching off: nobody takes part, so nothing is left armed for next time.
            box.IsChecked = on && view.State == TabState.Connected;
            view.InBroadcast = box.IsChecked == true;
        }
        UpdateBroadcastUi();
        ActiveTerminal?.Focus();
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
        BcBanner.Visibility = _broadcast ? Visibility.Visible : Visibility.Collapsed;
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

    /// <summary>The tab's main terminal (the one in TabItem.Content).</summary>
    TerminalView? ActiveTab => (Tabs.SelectedItem as TabItem)?.Content as TerminalView;

    /// <summary>The terminal that gets commands: in a split tab, the half that has the focus.</summary>
    TerminalView? ActiveTerminal => ActiveTab?.FocusedPane;

    void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != Tabs) return;
        if (CmdOnlyActive.IsChecked == true) RefreshCommands(); // the list follows the active machine
        var v = ActiveTerminal;
        if (v != null) Dispatcher.InvokeAsync(() => v.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    // ================= Commands (right) =================

    void RefreshCommands()
    {
        var filter = CommandFilter.Text.Trim();
        var collapsed = CommandTree.Items.OfType<TreeViewItem>()
            .Where(i => !i.IsExpanded).Select(i => i.Tag as string).ToHashSet();

        CommandTree.Items.Clear();
        // "Only for the active session": commands bound to other machines/folders are hidden.
        var active = CmdOnlyActive.IsChecked == true ? ActiveTerminal?.Session : null;
        var list = AppData.Commands.Where(c => active == null || c.AppliesTo(active)).Where(c => filter.Length == 0
            || c.Title.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || c.Command.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || (c.Description?.Contains(filter, StringComparison.CurrentCultureIgnoreCase) ?? false));

        var mono = new FontFamily("Cascadia Mono, Consolas, Courier New");
        foreach (var g in list.GroupBy(c => c.Group).OrderBy(g => g.Key.Length == 0).ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            ItemsControl parent = CommandTree;
            if (g.Key.Length > 0)
            {
                var gi = new TreeViewItem
                {
                    Header = new TextBlock { Text = "📁 " + g.Key, FontWeight = FontWeights.SemiBold },
                    Tag = g.Key,
                    IsExpanded = filter.Length > 0 || !collapsed.Contains(g.Key)
                };
                CommandTree.Items.Add(gi);
                parent = gi;
            }
            foreach (var c in g)
            {
                var sp = new StackPanel { Margin = new Thickness(0, 1, 0, 3) };
                sp.Children.Add(new TextBlock
                {
                    Text = c.Title + (CommandVars.Prompts(c.Command).Count > 0 ? "  ✎" : "") + (c.IsScoped ? "  📌" : ""),
                    FontWeight = FontWeights.Medium
                });
                sp.Children.Add(new TextBlock
                {
                    Text = c.Command.Replace("\r", "").Replace("\n", " ⏎ "),
                    FontFamily = mono, FontSize = 11.5, Foreground = Brushes.Gray,
                    TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 600
                });
                var tip = c.Command + (c.Description != null ? "\n\n" + c.Description : "")
                          + (c.IsScoped ? "\n\n📌 " + Loc.T("Cmd_ScopeTip", ScopeText(c)) : "");
                parent.Items.Add(new TreeViewItem { Header = sp, Tag = c, ToolTip = tip, Cursor = Cursors.Hand });
            }
        }
    }

    static string ScopeText(CommandEntry c) =>
        string.Join(", ", c.ShowForGroups.Select(g => "📁 " + g)
            .Concat(c.ShowForSessions.Select(id => AppData.Sessions.FirstOrDefault(s => s.Id == id)?.Name).OfType<string>()));

    void CmdOnlyActive_Changed(object sender, RoutedEventArgs e)
    {
        if (CommandTree == null) return;
        AppData.Settings.CommandsOnlyActive = CmdOnlyActive.IsChecked == true;
        AppData.SaveSettings();
        RefreshCommands();
    }

    CommandEntry? SelectedCommand => (CommandTree.SelectedItem as TreeViewItem)?.Tag as CommandEntry;

    void CommandFilter_TextChanged(object sender, TextChangedEventArgs e) => RefreshCommands();

    void CommandTree_Click(object sender, MouseButtonEventArgs e)
    {
        // Only a click on a command (not on a folder or its expander arrow) inserts it.
        var item = FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject);
        if (item?.Tag is CommandEntry c) InsertCommand(c, run: false);
    }

    void InsertCommand(CommandEntry c, bool run)
    {
        var t = ActiveTerminal;
        if (t == null || t.State != TabState.Connected)
        {
            // No connected terminal: copy instead, so the click is still useful.
            Clipboard.SetText(c.Command);
            ShowStatusTip(Loc.T("Cmd_CopiedNoTerminal"));
            return;
        }
        var answers = AskVariables(c);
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
        t.Focus();
    }

    // Last answers to {?Label} questions, offered again next time (this run only).
    readonly Dictionary<string, string> _lastAnswers = new(StringComparer.CurrentCultureIgnoreCase);

    /// <summary>Asks the {?Label} questions of a command. Null if the user cancelled.</summary>
    Dictionary<string, string>? AskVariables(CommandEntry c)
    {
        var answers = new Dictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var (label, def) in CommandVars.Prompts(c.Command))
        {
            var initial = _lastAnswers.TryGetValue(label, out var last) ? last : def;
            var r = PromptDialog.Ask(this, c.Title, label + ":", initial: initial);
            if (r == null) return null;
            answers[label] = r.Value.Value;
            _lastAnswers[label] = r.Value.Value;
        }
        return answers;
    }

    void ShowStatusTip(string text)
    {
        var tip = new ToolTip { Content = text, PlacementTarget = CommandTree, Placement = System.Windows.Controls.Primitives.PlacementMode.Top, IsOpen = true };
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) => { tip.IsOpen = false; timer.Stop(); };
        timer.Start();
    }

    void CommandMenu_Opened(object sender, RoutedEventArgs e)
    {
        bool has = SelectedCommand != null;
        foreach (var mi in CommandMenu.Items.OfType<MenuItem>().Take(5)) mi.IsEnabled = has;
    }

    void CommandInsert_Click(object sender, RoutedEventArgs e) { if (SelectedCommand is { } c) InsertCommand(c, false); }
    void CommandRun_Click(object sender, RoutedEventArgs e) { if (SelectedCommand is { } c) InsertCommand(c, true); }
    void CommandCopy_Click(object sender, RoutedEventArgs e) { if (SelectedCommand is { } c) Clipboard.SetText(c.Command); }

    void NewCommand_Click(object sender, RoutedEventArgs e)
    {
        var entry = new CommandEntry();
        if (CommandTree.SelectedItem is TreeViewItem { Tag: string g }) entry.Group = g;
        else if (SelectedCommand is { } cur) entry.Group = cur.Group;
        var d = new CommandDialog(entry) { Owner = this };
        if (d.ShowDialog() != true) return;
        AppData.Commands.Add(d.Result);
        AppData.SaveCommands();
        RefreshCommands();
    }

    void CommandEdit_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedCommand is not { } c) return;
        var d = new CommandDialog(c) { Owner = this };
        if (d.ShowDialog() != true) return;
        var i = AppData.Commands.FindIndex(x => x.Id == c.Id);
        if (i >= 0) AppData.Commands[i] = d.Result;
        AppData.SaveCommands();
        RefreshCommands();
    }

    void CommandDelete_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedCommand is not { } c) return;
        if (MessageBox.Show(this, Loc.T("Confirm_DeleteCommand", c.Title), AppInfo.Name,
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        AppData.Commands.RemoveAll(x => x.Id == c.Id);
        AppData.SaveCommands();
        RefreshCommands();
    }

    // ================= Toolbar =================

    void FontMinus_Click(object sender, RoutedEventArgs e) => ChangeFont(-1);
    void FontPlus_Click(object sender, RoutedEventArgs e) => ChangeFont(+1);

    void Files_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveTerminal is { } t) t.ToggleFiles();
        else MessageBox.Show(this, Loc.T("Files_NoTab"), "SFTP", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    void Appearance_Click(object sender, RoutedEventArgs e) =>
        AppearanceDialog.Show(this, () =>
        {
            foreach (var (_, view, _) in TabParts()) view.ApplyAppearance();
        });

    void ChangeFont(int delta)
    {
        var s = AppData.Settings;
        s.FontSize = Math.Clamp(s.FontSize + delta, 8, 32);
        foreach (var t in Tabs.Items.OfType<TabItem>().Select(i => i.Content).OfType<TerminalView>())
            t.SetFontSize(s.FontSize);
        AppData.SaveSettings();
    }

    // ================= Tab order and colors =================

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

    static object SessionHeader(SessionEntry s)
    {
        var text = (s.IsSerial ? "🔌 " : "🖥 ") + s.Name;
        if (TabColors.Brush(s.TabColor) is not { } b) return text;
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new Border { Width = 4, Height = 14, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 5, 0), Background = b, VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(new TextBlock { Text = text });
        return sp;
    }

    // ================= Keyboard shortcuts =================

    /// <summary>Shortcuts while a WPF control has the focus (the terminal sends its own via HandleShortcut).</summary>
    void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        bool ctrl = mods.HasFlag(ModifierKeys.Control), shift = mods.HasFlag(ModifierKeys.Shift), alt = mods.HasFlag(ModifierKeys.Alt);
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        string? k = null;
        if (ctrl && !alt && key == Key.Tab) k = shift ? "prevtab" : "nexttab";
        else if (ctrl && !shift && !alt && key == Key.PageDown) k = "nexttab";
        else if (ctrl && !shift && !alt && key == Key.PageUp) k = "prevtab";
        else if (ctrl && shift && !alt)
        {
            k = key switch
            {
                Key.W => "close", Key.T => "quick", Key.N => "new", Key.D => "dup",
                Key.R => "reconnect", Key.E => "files", Key.F => "search", Key.B => "bcast", Key.S => "split",
                Key.PageUp => "moveleft", Key.PageDown => "moveright",
                >= Key.D1 and <= Key.D9 => "tab" + (key - Key.D0),
                _ => null
            };
        }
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
                if (ActiveTab is { Pane: { } p } main && ReferenceEquals(main.FocusedPane, p)) main.CloseSplit(ask: true);
                else if (Tabs.SelectedItem is TabItem t) CloseTab(t);
                break;
            case "split": if (ActiveTab is { } st) st.Split(st.Session, vertical: false); break;
            case "quick": QuickFocus_Click(this, new RoutedEventArgs()); break;
            case "new": NewSession_Click(this, new RoutedEventArgs()); break;
            case "dup": if (ActiveTerminal is { } v) OpenTab(v.Session); break;
            case "reconnect": ActiveTerminal?.Reconnect(); break;
            case "files": ActiveTerminal?.ToggleFiles(); break;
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

    void Shortcuts_Click(object sender, RoutedEventArgs e) =>
        MessageBox.Show(this, Loc.T("Shortcuts_Text"), Loc.T("Mn_Shortcuts"), MessageBoxButton.OK, MessageBoxImage.Information);

    // ================= Menu =================

    void BuildThemeMenu()
    {
        MiTheme.Items.Clear();
        foreach (var m in Theme.Modes)
        {
            var mode = m;
            var mi = new MenuItem { Header = Loc.T("Theme_" + m), IsCheckable = true, IsChecked = m == Theme.Current };
            mi.Click += (_, _) =>
            {
                Theme.Apply(mode);
                AppData.Settings.Theme = mode;
                AppData.SaveSettings();
                BuildThemeMenu();
            };
            MiTheme.Items.Add(mi);
        }
    }

    void BuildLangMenu()
    {
        MiLang.Items.Clear();
        foreach (var (code, name) in Loc.Languages)
        {
            var c = code;
            var mi = new MenuItem { Header = name, IsCheckable = true, IsChecked = code == Loc.Current };
            mi.Click += (_, _) => SetLanguage(c);
            MiLang.Items.Add(mi);
        }
    }

    void SetLanguage(string code)
    {
        Loc.Apply(code);
        AppData.Settings.Language = code;
        AppData.SaveSettings();
        if (BuiltInCommands.Relocalize(AppData.Commands)) AppData.SaveCommands();
        RefreshSessions();   // the Favorites / Recent group names are texts too
        RefreshCommands();
        UpdateBroadcastUi();
        BuildThemeMenu(); // theme names are translated too
        BuildLangMenu();
    }

    /// <summary>The Terminal menu acts on the active tab: enable what makes sense there.</summary>
    void TermMenu_Opened(object sender, RoutedEventArgs e)
    {
        var t = ActiveTerminal;
        MiFiles.IsEnabled = t != null && !t.Session.IsSerial;
        MiSearch.IsEnabled = t != null;
        MiLog.IsEnabled = t != null;
        MiLog.IsChecked = t?.IsLogging == true;
        MiReconnect.IsEnabled = t?.State == TabState.Disconnected;
        MiBroadcast.IsChecked = _broadcast;
        var main = ActiveTab;
        MiSplitRight.IsEnabled = MiSplitDown.IsEnabled = main != null && main.Pane == null;
        MiSplitClose.IsEnabled = main?.Pane != null;
    }

    void MiSplitRight_Click(object sender, RoutedEventArgs e) { if (ActiveTab is { } m) m.Split(m.Session, vertical: false); }
    void MiSplitDown_Click(object sender, RoutedEventArgs e) { if (ActiveTab is { } m) m.Split(m.Session, vertical: true); }
    void MiSplitClose_Click(object sender, RoutedEventArgs e) => ActiveTab?.CloseSplit(ask: true);

    void MiBroadcast_Click(object sender, RoutedEventArgs e) => SetBroadcast(MiBroadcast.IsChecked);
    void MiSearch_Click(object sender, RoutedEventArgs e) => ActiveTerminal?.OpenSearch();
    void MiReconnect_Click(object sender, RoutedEventArgs e) => ActiveTerminal?.Reconnect();

    void MiLog_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveTerminal is not { } t) return;
        if (t.IsLogging) t.StopLog(); else t.StartLog();
    }

    void QuickFocus_Click(object sender, RoutedEventArgs e)
    {
        QuickBox.Focus();
        if (QuickBox.Template.FindName("PART_EditableTextBox", QuickBox) is TextBox tb) tb.SelectAll();
    }

    void Exit_Click(object sender, RoutedEventArgs e) => Close();

    // ================= Backups =================

    bool _restartAfterClose;

    void Backup_Click(object sender, RoutedEventArgs e)
    {
        if (!BackupDialog.Show(this)) return;
        // A restore is pending: it is applied at start. Restart now (the exit question still protects open connections).
        MessageBox.Show(this, Loc.T("Bk_Restart"), AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Information);
        _restartAfterClose = true;
        Close();
        _restartAfterClose = false; // closing was cancelled: the restore waits for the next start
    }

    /// <summary>First start with backups: ask where to save them. No choice = the default folder.</summary>
    void AskBackupFolderFirstTime()
    {
        var st = AppData.Settings;
        var r = MessageBox.Show(this, Loc.T("Bk_FirstAsk", Backup.DefaultFolder), Loc.T("Bk_Title"),
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (r == MessageBoxResult.Yes)
        {
            var d = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Bk_Folder") };
            if (d.ShowDialog(this) == true) st.BackupFolder = d.FolderName;
        }
        st.BackupFolderAsked = true;
        AppData.SaveSettings();
    }

    void OpenLogFolder_Click(object sender, RoutedEventArgs e)
    {
        System.IO.Directory.CreateDirectory(TerminalView.LogFolder);
        Process.Start(new ProcessStartInfo("explorer.exe", TerminalView.LogFolder) { UseShellExecute = true });
    }

    void KnownHosts_Click(object sender, RoutedEventArgs e) => KnownHostsDialog.Show(this);

    void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        System.IO.Directory.CreateDirectory(Storage.DataDir);
        Process.Start(new ProcessStartInfo("explorer.exe", Storage.DataDir) { UseShellExecute = true });
    }

    void About_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(this, Title + "\n\n" + Loc.T("About_Text"), Loc.T("Tb_About"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // ================= Updates =================

    Updater.Release? _update;
    bool _updating;

    async void UpdCheck_Click(object sender, RoutedEventArgs e) => await CheckUpdatesAsync(manual: true);

    void MiUpdAuto_Click(object sender, RoutedEventArgs e)
    {
        AppData.Settings.UpdateCheck = MiUpdAuto.IsChecked;
        AppData.Settings.UpdateCheckAsked = true;
        AppData.SaveSettings();
    }

    /// <summary>
    /// The only time the program contacts anything the user did not choose: ask first (privacy).
    /// No answer (closing the box) = No.
    /// </summary>
    void AskUpdateCheckFirstTime()
    {
        var r = MessageBox.Show(this, Loc.T("Upd_FirstAsk"), AppInfo.Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        var st = AppData.Settings;
        st.UpdateCheck = r == MessageBoxResult.Yes;
        st.UpdateCheckAsked = true;
        AppData.SaveSettings();
        MiUpdAuto.IsChecked = st.UpdateCheck;
    }

    /// <summary>Automatic check: silent on errors and when there is nothing new. Manual: always answers.</summary>
    async Task CheckUpdatesAsync(bool manual)
    {
        if (_updating) return;
        Updater.Release? r;
        try { r = await Updater.GetLatestAsync(); }
        catch (Exception ex)
        {
            if (manual) MessageBox.Show(this, Loc.T("Upd_CheckFailed", ex.Message), AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        AppData.Settings.LastUpdateCheck = DateTime.Now;
        AppData.SaveSettings();

        if (r == null || !Updater.IsNewer(r))
        {
            if (manual) MessageBox.Show(this, Loc.T("Upd_UpToDate", Updater.Current.ToString(3)), AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!manual && AppData.Settings.SkippedVersion == r.Version.ToString(3)) return;
        ShowUpdate(r);
    }

    void ShowUpdate(Updater.Release r)
    {
        _update = r;
        UpdText.Text = Loc.T("Upd_Available", r.Version.ToString(3), Updater.Current.ToString(3));
        UpdButtons.IsEnabled = true;
        UpdBanner.Visibility = Visibility.Visible;
    }

    void UpdWhatsNew_Click(object sender, RoutedEventArgs e) => Updater.OpenPage(_update?.PageUrl ?? Updater.ReleasesPage);

    void UpdLater_Click(object sender, RoutedEventArgs e) => UpdBanner.Visibility = Visibility.Collapsed;

    void UpdSkip_Click(object sender, RoutedEventArgs e)
    {
        if (_update != null)
        {
            AppData.Settings.SkippedVersion = _update.Version.ToString(3);
            AppData.SaveSettings();
        }
        UpdBanner.Visibility = Visibility.Collapsed;
    }

    async void UpdInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_update is not { } r || _updating) return;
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
            MessageBox.Show(this, Loc.T("Upd_Failed", ex.Message), AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
            Updater.OpenPage(r.PageUrl);
            return;
        }

        // The new exe is in place. Restart (the exit question still protects open connections).
        UpdText.Text = Loc.T("Upd_Ready", r.Version.ToString(3));
        MessageBox.Show(this, Loc.T("Upd_Restart", r.Version.ToString(3)), AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Information);
        _restartAfterClose = true;
        Close();
        _restartAfterClose = false; // closing was cancelled: the new version starts next time
        UpdBanner.Visibility = Visibility.Collapsed;
    }

    // ================= Window =================

    void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        var open = Tabs.Items.OfType<TabItem>().Select(t => t.Content).OfType<TerminalView>().ToList();
        int connected = open.Count(v => v.State == TabState.Connected);
        if (connected > 0 && MessageBox.Show(this, Loc.T("Confirm_Exit", connected), AppInfo.Name,
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            return;
        }

        var st = AppData.Settings;
        st.WindowMaximized = WindowState == WindowState.Maximized;
        var b = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        st.WindowWidth = b.Width;
        st.WindowHeight = b.Height;
        st.LeftPanelWidth = LeftCol.ActualWidth;
        st.RightPanelWidth = RightCol.ActualWidth;
        try { AppData.SaveSettings(); } catch { }
        try { Backup.OnExit(); } catch { }

        foreach (var v in open) v.Dispose();
        if (_restartAfterClose && Environment.ProcessPath is { } exe)
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
    }

    static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T)
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }
}
