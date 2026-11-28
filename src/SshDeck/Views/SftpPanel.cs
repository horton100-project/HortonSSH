using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Renci.SshNet;
using Renci.SshNet.Sftp;
using SshDeck.Services;
using SshDeck.Terminal;

namespace SshDeck.Views;

/// <summary>One row of the remote file list.</summary>
public sealed class RemoteItem
{
    public string Name { get; init; } = "";
    public string FullName { get; init; } = "";
    public bool IsDir { get; init; }
    public bool IsLink { get; init; }
    public long Length { get; init; }
    public DateTime Modified { get; init; }
    public string Perms { get; init; } = "";

    public string Display => (IsDir ? "📁 " : IsLink ? "🔗 " : "📄 ") + Name;
    public string SizeText => IsDir ? "" : SftpPanel.FormatSize(Length);
    public string ModifiedText => Modified.ToString("yyyy-MM-dd HH:mm");

    static string Rwx(bool r, bool w, bool x) => (r ? "r" : "-") + (w ? "w" : "-") + (x ? "x" : "-");

    public static RemoteItem From(ISftpFile f) => new()
    {
        Name = f.Name,
        FullName = f.FullName,
        IsDir = f.IsDirectory,
        IsLink = f.IsSymbolicLink,
        Length = f.Length,
        Modified = f.LastWriteTime,
        Perms = (f.IsDirectory ? "d" : f.IsSymbolicLink ? "l" : "-")
                + Rwx(f.OwnerCanRead, f.OwnerCanWrite, f.OwnerCanExecute)
                + Rwx(f.GroupCanRead, f.GroupCanWrite, f.GroupCanExecute)
                + Rwx(f.OthersCanRead, f.OthersCanWrite, f.OthersCanExecute)
    };
}

/// <summary>
/// SFTP file browser shown next to the terminal in a tab. Opens its own SFTP session
/// over the same route (jump hosts included) with the credentials the terminal used.
/// </summary>
public sealed class SftpPanel : UserControl, IDisposable
{
    readonly TerminalView _term;
    SftpClient? _sftp;
    SshRoute? _route;
    string _cwd = "/";
    string _home = "/";
    bool _busy, _connecting, _disposed;

    readonly TextBox _pathBox = new() { Padding = new Thickness(3), VerticalContentAlignment = VerticalAlignment.Center };
    readonly ListView _list = new() { SelectionMode = SelectionMode.Extended };
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 4, 2, 0) };
    readonly ProgressBar _progress = new() { Height = 4, Margin = new Thickness(0, 4, 0, 0), Maximum = 100, Visibility = Visibility.Collapsed };
    readonly Border _overlay = new() { Padding = new Thickness(16), Visibility = Visibility.Collapsed };
    readonly TextBlock _overlayText = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 10) };
    readonly Button _retry = new() { Padding = new Thickness(10, 3, 10, 3), HorizontalAlignment = HorizontalAlignment.Center };
    readonly List<Button> _needSession = new();
    readonly List<Button> _needSelection = new();
    readonly Button _renameBtn;
    readonly Button _cancelBtn = new() { Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(6, 4, 0, 0), Visibility = Visibility.Collapsed };

    public SftpPanel(TerminalView term)
    {
        _term = term;
        AllowDrop = true;

        var root = new DockPanel { Margin = new Thickness(0, 0, 4, 0) };

        // Row 1: navigation
        var nav = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var close = Btn("✕", null, "Sftp_Close", () => _term.ToggleFiles(), session: false);
        close.Margin = new Thickness(4, 0, 0, 0);
        DockPanel.SetDock(close, Dock.Right);
        nav.Children.Add(close);
        foreach (var b in new[]
                 {
                     Btn("⬆", null, "Sftp_Up", () => _ = Navigate(ParentDir(_cwd))),
                     Btn("🏠", null, "Sftp_Home", () => _ = Navigate(_home)),
                     Btn("⟳", null, "Sftp_Refresh", () => _ = Navigate(_cwd)),
                 })
        {
            DockPanel.SetDock(b, Dock.Left);
            nav.Children.Add(b);
        }
        nav.Children.Add(_pathBox);
        _pathBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && _pathBox.Text.Trim().Length > 0 && _sftp != null)
            {
                _ = Navigate(_pathBox.Text.Trim());
                e.Handled = true;
            }
        };
        DockPanel.SetDock(nav, Dock.Top);
        root.Children.Add(nav);

        // Row 2: actions
        var actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        actions.Children.Add(Btn(null, "Sftp_Upload", null, () => _ = UploadFilesDialog()));
        actions.Children.Add(Btn(null, "Sftp_UploadFolder", null, () => _ = UploadFolderDialog()));
        actions.Children.Add(Btn(null, "Sftp_Download", null, () => _ = Download(Selected()), selection: true));
        actions.Children.Add(Btn(null, "Sftp_NewFolder", null, () => _ = NewFolder()));
        _renameBtn = Btn(null, "Sftp_Rename", null, () => _ = Rename());
        actions.Children.Add(_renameBtn);
        actions.Children.Add(Btn(null, "Sftp_Delete", null, () => _ = Delete(), selection: true));
        DockPanel.SetDock(actions, Dock.Top);
        root.Children.Add(actions);

        // Bottom: status
        var bottom = new StackPanel();
        var progRow = new DockPanel();
        _cancelBtn.SetResourceReference(ContentProperty, "Sftp_Cancel");
        _cancelBtn.Click += (_, _) =>
        {
            _cts?.Cancel();
            _cancelBtn.IsEnabled = false;
            SetStatus(Loc.T("Sftp_Cancelling"));
        };
        DockPanel.SetDock(_cancelBtn, Dock.Right);
        progRow.Children.Add(_cancelBtn);
        _progress.VerticalAlignment = VerticalAlignment.Center;
        progRow.Children.Add(_progress);
        bottom.Children.Add(progRow);
        bottom.Children.Add(_status);
        var hint = new TextBlock { Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 4, 2, 0) };
        hint.SetResourceReference(TextBlock.TextProperty, "Sftp_DropHint");
        bottom.Children.Add(hint);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        // Center: file list + message overlay
        var gv = new GridView();
        gv.Columns.Add(Col("Sftp_ColName", nameof(RemoteItem.Display), 220));
        gv.Columns.Add(Col("Sftp_ColSize", nameof(RemoteItem.SizeText), 80));
        gv.Columns.Add(Col("Sftp_ColModified", nameof(RemoteItem.ModifiedText), 125));
        gv.Columns.Add(Col("Sftp_ColPerms", nameof(RemoteItem.Perms), 95));
        _list.View = gv;
        _list.MouseDoubleClick += (_, _) => { if (_list.SelectedItem is RemoteItem i && _sftp != null) _ = Open(i); };
        _list.SelectionChanged += (_, _) => UpdateButtons();
        _list.KeyDown += List_KeyDown;
        _list.ContextMenu = BuildMenu();

        var overlayContent = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        overlayContent.Children.Add(_overlayText);
        _retry.SetResourceReference(ContentProperty, "Sftp_Retry");
        _retry.Click += (_, _) => Activate();
        overlayContent.Children.Add(_retry);
        _overlay.Child = overlayContent;

        var center = new Grid();
        center.Children.Add(_list);
        center.Children.Add(_overlay);
        root.Children.Add(center);

        // Drag files from Explorer = upload to the current folder
        DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && _sftp != null && !_busy
                ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && _sftp != null && !_busy)
                _ = Upload(paths);
            e.Handled = true;
        };

        Content = root;
        UpdateButtons();
    }

    // ---------- UI helpers ----------

    Button Btn(string? text, string? textKey, string? tipKey, Action click, bool session = true, bool selection = false)
    {
        var b = new Button { Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 4, 4), MinWidth = 30 };
        if (text != null) b.Content = text; else b.SetResourceReference(ContentProperty, textKey!);
        if (tipKey != null) b.SetResourceReference(ToolTipProperty, tipKey);
        b.Click += (_, _) => click();
        if (selection) _needSelection.Add(b);
        else if (session) _needSession.Add(b);
        return b;
    }

    static GridViewColumn Col(string key, string path, double width)
    {
        var h = new TextBlock();
        h.SetResourceReference(TextBlock.TextProperty, key);
        return new GridViewColumn { Header = h, DisplayMemberBinding = new Binding(path), Width = width };
    }

    ContextMenu BuildMenu()
    {
        var m = new ContextMenu();
        MenuItem Item(string key, Action a)
        {
            var mi = new MenuItem();
            mi.SetResourceReference(HeaderedItemsControl.HeaderProperty, key);
            mi.Click += (_, _) => a();
            m.Items.Add(mi);
            return mi;
        }
        var dl = Item("Sftp_Download", () => _ = Download(Selected()));
        var rn = Item("Sftp_Rename", () => _ = Rename());
        var del = Item("Sftp_Delete", () => _ = Delete());
        m.Items.Add(new Separator());
        var nf = Item("Sftp_NewFolder", () => _ = NewFolder());
        var rf = Item("Sftp_Refresh", () => _ = Navigate(_cwd));
        m.Opened += (_, _) =>
        {
            bool ok = _sftp != null && !_busy;
            int n = _list.SelectedItems.Count;
            dl.IsEnabled = del.IsEnabled = ok && n > 0;
            rn.IsEnabled = ok && n == 1;
            nf.IsEnabled = rf.IsEnabled = ok;
        };
        return m;
    }

    void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (_sftp == null || _busy) return;
        switch (e.Key)
        {
            case Key.Enter when _list.SelectedItem is RemoteItem i: _ = Open(i); break;
            case Key.Delete: _ = Delete(); break;
            case Key.F2: _ = Rename(); break;
            case Key.F5: _ = Navigate(_cwd); break;
            case Key.Back: _ = Navigate(ParentDir(_cwd)); break;
            default: return;
        }
        e.Handled = true;
    }

    void UpdateButtons()
    {
        bool ok = _sftp != null && !_busy;
        int n = _list.SelectedItems.Count;
        foreach (var b in _needSession) b.IsEnabled = ok;
        foreach (var b in _needSelection) b.IsEnabled = ok && n > 0;
        _renameBtn.IsEnabled = ok && n == 1;
        _pathBox.IsEnabled = ok;
    }

    List<RemoteItem> Selected() => _list.SelectedItems.OfType<RemoteItem>().ToList();

    void SetStatus(string text, bool error = false)
    {
        _status.Text = text;
        _status.Foreground = error ? Brushes.IndianRed : Brushes.Gray;
    }

    void ShowMessage(string text, bool retry)
    {
        _overlayText.Text = text;
        _retry.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
        _overlay.Visibility = Visibility.Visible;
        _list.ItemsSource = null;
        UpdateButtons();
    }

    MessageBoxResult Msg(string text, MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.Information)
    {
        var w = Window.GetWindow(this);
        return w != null ? MessageBox.Show(w, text, "SFTP", buttons, icon) : MessageBox.Show(text, "SFTP", buttons, icon);
    }

    static string Names(IEnumerable<string> names)
    {
        var list = names.ToList();
        var s = string.Join("\n", list.Take(10).Select(n => "• " + n));
        if (list.Count > 10) s += "\n" + Loc.T("Sftp_AndMore", list.Count - 10);
        return s;
    }

    public static string FormatSize(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double v = bytes;
        int i = 0;
        while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
        return i == 0 ? $"{bytes} B" : $"{v:0.#} {units[i]}";
    }

    static string Join(string dir, string name) => dir.EndsWith('/') ? dir + name : dir + "/" + name;

    static string ParentDir(string path)
    {
        if (path == "/" || path.Length == 0) return "/";
        var p = path.TrimEnd('/');
        var i = p.LastIndexOf('/');
        return i <= 0 ? "/" : p[..i];
    }

    static bool ValidName(string n) => n.Length > 0 && !n.Contains('/') && n != "." && n != "..";

    static string LocalSafe(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name;
    }

    // ---------- background work ----------

    CancellationTokenSource? _cts;
    bool _cancelled;   // the last RunAsync was stopped with the Cancel button

    Task<bool> RunAsync(string status, Action work, bool quiet = false) =>
        RunAsync(status, _ => work(), quiet, cancellable: false);

    async Task<bool> RunAsync(string status, Action<CancellationToken> work, bool quiet = false, bool cancellable = false)
    {
        if (_busy || _sftp == null) return false;
        _busy = true;
        _cancelled = false;
        using var cts = new CancellationTokenSource();
        _cts = cts;
        _cancelBtn.IsEnabled = true;
        _cancelBtn.Visibility = cancellable ? Visibility.Visible : Visibility.Collapsed;
        UpdateButtons();
        SetStatus(status);
        _progress.IsIndeterminate = true;
        _progress.Visibility = Visibility.Visible;
        try
        {
            await Task.Run(() => work(cts.Token));
            SetStatus("");
            return true;
        }
        catch (Exception) when (cts.IsCancellationRequested)
        {
            _cancelled = true;
            SetStatus(Loc.T("Sftp_Cancelled"));
            return false;
        }
        catch (Exception ex)
        {
            if (!quiet) SetStatus(ex.Message, error: true);
            else SetStatus("");
            if (_sftp?.IsConnected != true) ShowDisconnected(ex.Message);
            return false;
        }
        finally
        {
            _cts = null;
            _cancelBtn.Visibility = Visibility.Collapsed;
            _busy = false;
            _progress.Visibility = Visibility.Collapsed;
            UpdateButtons();
        }
    }

    /// <summary>Progress callback for SSH.NET (background thread); updates the UI at most 10x per second.</summary>
    Action<ulong> Progress(string name, long total)
    {
        var sw = Stopwatch.StartNew();
        long last = -1000;
        return done =>
        {
            var ms = sw.ElapsedMilliseconds;
            if (ms - last < 100 && (long)done < total) return;
            last = ms;
            Dispatcher.InvokeAsync(() =>
            {
                _progress.IsIndeterminate = total <= 0;
                if (total > 0) _progress.Value = Math.Min(100, 100.0 * done / total);
                _status.Foreground = Brushes.Gray;
                _status.Text = Loc.T("Sftp_Transfer", name, FormatSize((long)done), FormatSize(total));
            });
        };
    }

    // ---------- connection ----------

    /// <summary>Connects if not connected yet. Called when the panel is shown.</summary>
    public async void Activate()
    {
        if (_disposed || _connecting || _sftp?.IsConnected == true) return;
        if (!_term.CanOpenSftp)
        {
            ShowMessage(Loc.T("Sftp_NotConnected"), retry: true);
            return;
        }

        _connecting = true;
        ShowMessage(Loc.T("Sftp_Connecting"), retry: false);
        try
        {
            var (client, route) = await Task.Run(() => _term.ConnectSftp());
            if (_disposed) { client.Dispose(); route.Dispose(); return; }
            CloseSession();
            _sftp = client;
            _route = route;
            route.Error += msg => Dispatcher.InvokeAsync(() => { if (ReferenceEquals(_route, route)) ShowDisconnected(msg); });

            _home = await Task.Run(() => client.WorkingDirectory);
            _overlay.Visibility = Visibility.Collapsed;
            await Navigate(_home);
        }
        catch (Exception ex)
        {
            ShowMessage(Loc.T("Sftp_ConnectFailed", ex.Message), retry: true);
        }
        finally
        {
            _connecting = false;
            UpdateButtons();
        }
    }

    void ShowDisconnected(string? reason)
    {
        if (_disposed) return;
        CloseSession();
        ShowMessage(Loc.T("Sftp_Disconnected", reason ?? ""), retry: true);
    }

    void CloseSession()
    {
        var c = _sftp;
        var r = _route;
        _sftp = null;
        _route = null;
        try { c?.Dispose(); } catch { }
        try { r?.Dispose(); } catch { }
    }

    public void Dispose()
    {
        _disposed = true;
        CloseSession();
    }

    // ---------- operations ----------

    async Task<bool> Navigate(string path, bool quiet = false)
    {
        var sftp = _sftp;
        if (sftp == null) return false;
        List<RemoteItem> items = new();
        var ok = await RunAsync(Loc.T("Sftp_Loading"), () =>
        {
            items = sftp.ListDirectory(path)
                .Where(f => f.Name != "." && f.Name != "..")
                .Select(RemoteItem.From)
                .OrderByDescending(i => i.IsDir)
                .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }, quiet);
        if (!ok) return false;

        _cwd = path.Length > 1 ? path.TrimEnd('/') : path;
        _pathBox.Text = _cwd;
        _list.ItemsSource = items;
        if (items.Count > 0) _list.ScrollIntoView(items[0]);
        return true;
    }

    async Task Open(RemoteItem i)
    {
        if (i.IsDir) { await Navigate(i.FullName); return; }
        // A link may point to a folder: try to open it, otherwise download it.
        if (i.IsLink && await Navigate(i.FullName, quiet: true)) return;
        await Download(new List<RemoteItem> { i });
    }

    async Task UploadFilesDialog()
    {
        var dlg = new OpenFileDialog { Multiselect = true, Title = Loc.T("Sftp_UploadTitle", _cwd) };
        if (dlg.ShowDialog(Window.GetWindow(this)) == true) await Upload(dlg.FileNames);
    }

    async Task UploadFolderDialog()
    {
        var dlg = new OpenFolderDialog { Multiselect = true, Title = Loc.T("Sftp_UploadTitle", _cwd) };
        if (dlg.ShowDialog(Window.GetWindow(this)) == true) await Upload(dlg.FolderNames);
    }

    /// <summary>Uploads files and whole folders (recursively) into the current remote folder.</summary>
    async Task Upload(IReadOnlyList<string> localPaths)
    {
        var sftp = _sftp;
        if (sftp == null) return;
        var tops = localPaths.Select(p => p.TrimEnd('\\', '/'))
                             .Where(p => File.Exists(p) || Directory.Exists(p))
                             .ToList();
        if (tops.Count == 0) return;
        var cwd = _cwd;

        var existing = new List<string>();
        if (!await RunAsync(Loc.T("Sftp_Checking"), () =>
                existing = tops.Select(p => Path.GetFileName(p)).Where(n => sftp.Exists(Join(cwd, n))).ToList()))
            return;

        bool overwrite = true;
        if (existing.Count > 0)
        {
            var r = Msg(Loc.T("Sftp_OverwriteQ", existing.Count, Names(existing)), MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel) return;
            overwrite = r == MessageBoxResult.Yes;
        }

        int done = 0, skipped = 0;
        var ok = await RunAsync(Loc.T("Sftp_Uploading"), ct =>
        {
            // 1. Plan: folders to create (parents first) and files to send.
            var dirs = new List<string>();
            var plan = new List<(string Local, string Remote, long Size)>();
            foreach (var top in tops)
            {
                var name = Path.GetFileName(top);
                if (File.Exists(top)) plan.Add((top, Join(cwd, name), new FileInfo(top).Length));
                else PlanLocalDir(new DirectoryInfo(top), Join(cwd, name), dirs, plan, ct);
            }

            // 2. Folders (existing ones are merged into).
            foreach (var d in dirs)
            {
                ct.ThrowIfCancellationRequested();
                if (!sftp.Exists(d)) sftp.CreateDirectory(d);
            }

            // 3. Files.
            for (int k = 0; k < plan.Count; k++)
            {
                ct.ThrowIfCancellationRequested();
                var (local, remote, size) = plan[k];
                if (!overwrite && sftp.Exists(remote)) { skipped++; continue; }
                var label = $"{Path.GetFileName(local)} ({k + 1}/{plan.Count})";
                using var s = new CancelStream(File.OpenRead(local), ct);
                try
                {
                    sftp.UploadFile(s, remote, true, Progress(label, size));
                }
                catch (Exception) when (ct.IsCancellationRequested)
                {
                    try { sftp.DeleteFile(remote); } catch { } // no half file left on the server
                    throw;
                }
                done++;
            }
        }, cancellable: true);

        bool cancelled = _cancelled;
        var err = ok || cancelled ? null : _status.Text;   // keep the message visible after the refresh
        await Navigate(cwd);
        if (ok) SetStatus(Loc.T("Sftp_UploadDone", done) + (skipped > 0 ? " " + Loc.T("Sftp_Skipped", skipped) : ""));
        else if (cancelled) SetStatus(Loc.T("Sftp_CancelledDone", done));
        else if (err != null) SetStatus(err, error: true);
    }

    static void PlanLocalDir(DirectoryInfo dir, string remote, List<string> dirs,
                             List<(string Local, string Remote, long Size)> plan, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        dirs.Add(remote);
        foreach (var f in dir.EnumerateFiles())
            plan.Add((f.FullName, Join(remote, f.Name), f.Length));
        foreach (var d in dir.EnumerateDirectories())
            if (!d.Attributes.HasFlag(FileAttributes.ReparsePoint)) // skip junctions/links: no endless loops
                PlanLocalDir(d, Join(remote, d.Name), dirs, plan, ct);
    }

    /// <summary>Downloads files and whole folders (recursively).</summary>
    async Task Download(List<RemoteItem> items)
    {
        var sftp = _sftp;
        if (sftp == null || items.Count == 0) return;

        var owner = Window.GetWindow(this);
        string? singleTarget = null, folder = null;
        bool overwrite = true;
        if (items.Count == 1 && !items[0].IsDir)
        {
            var dlg = new SaveFileDialog { FileName = LocalSafe(items[0].Name), Title = Loc.T("Sftp_DownloadTitle") };
            if (dlg.ShowDialog(owner) != true) return; // the dialog itself asks before overwriting
            singleTarget = dlg.FileName;
        }
        else
        {
            var dlg = new OpenFolderDialog { Title = Loc.T("Sftp_DownloadTitle") };
            if (dlg.ShowDialog(owner) != true) return;
            folder = dlg.FolderName;
            var exists = items.Select(i => LocalSafe(i.Name))
                              .Where(n => File.Exists(Path.Combine(folder, n)) || Directory.Exists(Path.Combine(folder, n)))
                              .ToList();
            if (exists.Count > 0)
            {
                var r = Msg(Loc.T("Sftp_LocalOverwriteQ", exists.Count, Names(exists)), MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (r == MessageBoxResult.Cancel) return;
                overwrite = r == MessageBoxResult.Yes;
            }
        }

        int done = 0, skipped = 0, links = 0;
        var ok = await RunAsync(Loc.T("Sftp_Downloading"), ct =>
        {
            // 1. Plan (lists the remote folders).
            var dirs = new List<string>();
            var plan = new List<(string Remote, string Local, long Size)>();
            if (singleTarget != null) plan.Add((items[0].FullName, singleTarget, items[0].Length));
            else
            {
                foreach (var i in items)
                {
                    var local = Path.Combine(folder!, LocalSafe(i.Name));
                    if (i.IsDir) PlanRemoteDir(sftp, i.FullName, local, dirs, plan, ref links, ct);
                    else plan.Add((i.FullName, local, i.Length));
                }
            }

            // 2. Local folders.
            foreach (var d in dirs) Directory.CreateDirectory(d);

            // 3. Files, each into a temporary .part file first.
            for (int k = 0; k < plan.Count; k++)
            {
                ct.ThrowIfCancellationRequested();
                var (remote, local, size) = plan[k];
                if (!overwrite && File.Exists(local)) { skipped++; continue; }
                var label = $"{Path.GetFileName(local)} ({k + 1}/{plan.Count})";
                var tmp = local + ".part";
                try
                {
                    using (var fs = new CancelStream(File.Create(tmp), ct))
                        sftp.DownloadFile(remote, fs, Progress(label, size));
                    File.Move(tmp, local, overwrite: true);
                    done++;
                }
                catch
                {
                    try { File.Delete(tmp); } catch { }
                    throw;
                }
            }
        }, cancellable: true);

        var target = singleTarget != null ? Path.GetDirectoryName(singleTarget) : folder;
        if (ok)
            SetStatus(Loc.T("Sftp_DownloadDone", done, target ?? "")
                      + (skipped > 0 ? " " + Loc.T("Sftp_Skipped", skipped) : "")
                      + (links > 0 ? " " + Loc.T("Sftp_LinksSkipped", links) : ""));
        else if (_cancelled) SetStatus(Loc.T("Sftp_CancelledDone", done));
    }

    static void PlanRemoteDir(SftpClient sftp, string remote, string local, List<string> dirs,
                              List<(string Remote, string Local, long Size)> plan, ref int links, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        dirs.Add(local);
        foreach (var f in sftp.ListDirectory(remote))
        {
            if (f.Name is "." or "..") continue;
            // Symbolic links are skipped: they can point outside the folder or loop back into it.
            if (f.IsSymbolicLink) { links++; continue; }
            var lp = Path.Combine(local, LocalSafe(f.Name));
            if (f.IsDirectory) PlanRemoteDir(sftp, f.FullName, lp, dirs, plan, ref links, ct);
            else if (f.IsRegularFile) plan.Add((f.FullName, lp, f.Length));
        }
    }

    async Task NewFolder()
    {
        var sftp = _sftp;
        if (sftp == null) return;
        var r = PromptDialog.Ask(Window.GetWindow(this), "SFTP", Loc.T("Sftp_NewFolderName"));
        if (r == null) return;
        var name = r.Value.Value.Trim();
        if (!ValidName(name)) { Msg(Loc.T("Sftp_BadName"), icon: MessageBoxImage.Warning); return; }
        var cwd = _cwd;
        if (await RunAsync(Loc.T("Sftp_Working"), () => sftp.CreateDirectory(Join(cwd, name))))
            await Navigate(cwd);
    }

    async Task Rename()
    {
        var sftp = _sftp;
        if (sftp == null || _list.SelectedItems.Count != 1 || _list.SelectedItem is not RemoteItem item) return;
        var r = PromptDialog.Ask(Window.GetWindow(this), "SFTP", Loc.T("Sftp_RenameTo"), initial: item.Name);
        if (r == null) return;
        var name = r.Value.Value.Trim();
        if (name == item.Name) return;
        if (!ValidName(name)) { Msg(Loc.T("Sftp_BadName"), icon: MessageBoxImage.Warning); return; }
        var cwd = _cwd;
        if (await RunAsync(Loc.T("Sftp_Working"), () => sftp.RenameFile(item.FullName, Join(cwd, name))))
            await Navigate(cwd);
    }

    async Task Delete()
    {
        var sftp = _sftp;
        var items = Selected();
        if (sftp == null || items.Count == 0) return;
        if (Msg(Loc.T("Sftp_DeleteQ", Names(items.Select(i => i.Display))), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        var notEmpty = Loc.T("Sftp_DirNotEmpty"); // read on the UI thread
        var cwd = _cwd;
        var ok = await RunAsync(Loc.T("Sftp_Deleting"), () =>
        {
            foreach (var i in items)
            {
                if (i.IsDir)
                {
                    // Only empty folders: a recursive delete over SFTP is too easy to get wrong.
                    if (sftp.ListDirectory(i.FullName).Any(f => f.Name != "." && f.Name != ".."))
                        throw new InvalidOperationException(string.Format(notEmpty, i.Name));
                    sftp.DeleteDirectory(i.FullName);
                }
                else sftp.DeleteFile(i.FullName);
            }
        });
        var err = ok ? null : _status.Text;   // keep the error visible after the refresh
        await Navigate(cwd);
        if (err != null) SetStatus(err, error: true);
    }
}

/// <summary>Stream wrapper: throws when cancelled, which stops an SSH.NET upload/download in the middle of a file.</summary>
sealed class CancelStream : Stream
{
    readonly Stream _s;
    readonly CancellationToken _ct;

    public CancelStream(Stream s, CancellationToken ct) { _s = s; _ct = ct; }

    public override int Read(byte[] buffer, int offset, int count)
    {
        _ct.ThrowIfCancellationRequested();
        return _s.Read(buffer, offset, count);
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        _ct.ThrowIfCancellationRequested();
        _s.Write(buffer, offset, count);
    }

    public override bool CanRead => _s.CanRead;
    public override bool CanSeek => _s.CanSeek;
    public override bool CanWrite => _s.CanWrite;
    public override long Length => _s.Length;
    public override long Position { get => _s.Position; set => _s.Position = value; }
    public override void Flush() => _s.Flush();
    public override long Seek(long offset, SeekOrigin origin) => _s.Seek(offset, origin);
    public override void SetLength(long value) => _s.SetLength(value);

    protected override void Dispose(bool disposing)
    {
        if (disposing) _s.Dispose();
        base.Dispose(disposing);
    }
}
