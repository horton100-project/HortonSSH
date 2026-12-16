using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using HortonSSH.Services;
using HortonSSH.Terminal;
using Renci.SshNet;
using Renci.SshNet.Sftp;

namespace HortonSSH.Views;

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
    /// <summary>Unix permission bits (9 low bits, e.g. 0755), or -1 when not known (VNC file transfer).</summary>
    public int Mode { get; init; } = -1;

    public string Display => (IsDir ? "📁 " : IsLink ? "🔗 " : "📄 ") + Visible(Name);

    /// <summary>
    /// A name for showing: control and invisible formatting characters (e.g. U+202E, which turns
    /// "invoice\u202Efdp.exe" into "invoiceexe.pdf" on screen) become "?", so a name cannot pretend to be another.
    /// </summary>
    public static string Visible(string name) =>
        string.Concat(name.Select(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format ? '?' : c));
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
        Mode = (f.OwnerCanRead ? 256 : 0) | (f.OwnerCanWrite ? 128 : 0) | (f.OwnerCanExecute ? 64 : 0)
             | (f.GroupCanRead ? 32 : 0) | (f.GroupCanWrite ? 16 : 0) | (f.GroupCanExecute ? 8 : 0)
             | (f.OthersCanRead ? 4 : 0) | (f.OthersCanWrite ? 2 : 0) | (f.OthersCanExecute ? 1 : 0),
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
    IRemoteFs? _fs;
    string _cwd = "/";
    string _home = "/";
    bool _busy, _connecting, _disposed;

    static readonly double[] ColWidths = { 230, 80, 125, 95 };

    readonly TextBox _pathBox = new() { VerticalContentAlignment = VerticalAlignment.Center };
    readonly ListBox _list = new() { SelectionMode = SelectionMode.Multiple };
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 4, 2, 0) };
    readonly TextBlock _plainWarn = new()
    {
        Text = Loc.T("VncFt_PlainPanel"), TextWrapping = TextWrapping.Wrap, FontSize = 11,
        Foreground = Brushes.DarkOrange, Margin = new Thickness(2, 0, 2, 4), IsVisible = false
    };
    readonly ProgressBar _progress = new() { Height = 4, Margin = new Thickness(0, 4, 0, 0), Maximum = 100, IsVisible = false };
    readonly Border _overlay = new() { Padding = new Thickness(16), IsVisible = false };
    readonly TextBlock _overlayText = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 10) };
    readonly Button _retry = new() { HorizontalAlignment = HorizontalAlignment.Center };
    readonly List<Button> _needSession = new();
    readonly List<Button> _needSelection = new();
    readonly Button _renameBtn;
    readonly Button _permsBtn;
    readonly Button _cancelBtn = new() { Margin = new Thickness(6, 4, 0, 0), IsVisible = false };

    /// <summary>Automatic refresh: the list is read again every few seconds while the panel is shown.</summary>
    readonly DispatcherTimer _autoTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    bool _autoBusy;
    DateTime _lastAuto;
    string _sig = ""; // what the list shows now (names, sizes, times): rebuilt only when it changed

    static string Signature(List<RemoteItem> items) =>
        string.Join("\n", items.Select(i => $"{i.Name}|{i.IsDir}|{i.Length}|{i.Modified.Ticks}"));

    public SftpPanel(TerminalView term)
    {
        _term = term;
        var root = new DockPanel { Margin = new Thickness(0, 0, 4, 0) };
        _autoTimer.Tick += (_, _) => _ = AutoRefresh();
        _autoTimer.Start();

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
        var auto = new ToggleButton
        {
            Content = "A", MinWidth = 32, Margin = new Thickness(0, 0, 4, 4),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            IsChecked = AppData.Settings.SftpAutoRefresh
        };
        ToolTip.SetTip(auto, Loc.T("Sftp_AutoTip"));
        auto.Click += (_, _) =>
        {
            AppData.Settings.SftpAutoRefresh = auto.IsChecked == true;
            AppData.SaveSettings();
        };
        DockPanel.SetDock(auto, Dock.Left);
        nav.Children.Add(auto);
        nav.Children.Add(_pathBox);
        _pathBox.KeyDown += (_, e) =>
        {
            var p = (_pathBox.Text ?? "").Trim();
            if (e.Key == Key.Enter && p.Length > 0 && _fs != null)
            {
                _ = Navigate(p);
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
        _permsBtn = Btn(null, "Sftp_Perms", "Sftp_PermsTip", () => _ = Permissions(), selection: true);
        actions.Children.Add(_permsBtn);
        DockPanel.SetDock(actions, Dock.Top);
        root.Children.Add(actions);

        // A VNC server's own file transfer is not encrypted: said once, above the list
        DockPanel.SetDock(_plainWarn, Dock.Top);
        root.Children.Add(_plainWarn);

        // Bottom: progress and status
        var bottom = new StackPanel();
        var progRow = new DockPanel();
        _cancelBtn.Content = Loc.T("Sftp_Cancel");
        _cancelBtn.Click += (_, _) =>
        {
            _cts?.Cancel();
            _cancelBtn.IsEnabled = false;
            SetStatus(Loc.T("Sftp_Cancelling"));
            // A server that does not answer would keep the work waiting: after a few seconds the
            // connection is closed (the work then ends; "Reconnect" opens a new one).
            var fs = _fs;
            var cts = _cts;
            DispatcherTimer.RunOnce(() =>
            {
                if (_busy && cts != null && ReferenceEquals(_cts, cts) && ReferenceEquals(_fs, fs))
                    ShowDisconnected(Loc.T("Sftp_Cancelled"));
            }, TimeSpan.FromSeconds(5));
        };
        DockPanel.SetDock(_cancelBtn, Dock.Right);
        progRow.Children.Add(_cancelBtn);
        _progress.VerticalAlignment = VerticalAlignment.Center;
        progRow.Children.Add(_progress);
        bottom.Children.Add(progRow);
        bottom.Children.Add(_status);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        // Column headers
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 2) };
        string[] heads = { "Sftp_ColName", "Sftp_ColSize", "Sftp_ColModified", "Sftp_ColPerms" };
        for (int i = 0; i < heads.Length; i++)
            head.Children.Add(new TextBlock { Text = Loc.T(heads[i]), Width = ColWidths[i], FontWeight = FontWeight.SemiBold, FontSize = 12 });
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        // Center: file list + message overlay
        _list.DoubleTapped += (_, _) => { if (_list.SelectedItem is ListBoxItem { Tag: RemoteItem i } && _fs != null) _ = Open(i); };
        _list.SelectionChanged += (_, _) => UpdateButtons();
        _list.KeyDown += List_KeyDown;
        _list.ContextMenu = BuildMenu();

        var overlayContent = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        overlayContent.Children.Add(_overlayText);
        _retry.Content = Loc.T("Sftp_Retry");
        _retry.Click += (_, _) => Activate();
        overlayContent.Children.Add(_retry);
        _overlay.Child = overlayContent;

        var center = new Grid();
        center.Children.Add(_list);
        center.Children.Add(_overlay);
        root.Children.Add(center);

        // Drag files / folders from the file manager = upload to the current folder
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragOverHandler(this, (_, e) =>
        {
            e.DragEffects = e.DataTransfer.Formats.Contains(DataFormat.File) && _fs != null && !_busy
                ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        DragDrop.AddDropHandler(this, (_, e) =>
        {
            e.Handled = true;
            if (_fs == null || _busy) return;
            var paths = e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
            if (paths is { Count: > 0 }) _ = Upload(paths);
        });
        var hint = new TextBlock { Text = Loc.T("Sftp_DropHint"), Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 4, 2, 0) };
        bottom.Children.Add(hint);

        Content = root;
        UpdateButtons();
    }

    // ---------- UI helpers ----------

    Button Btn(string? text, string? textKey, string? tipKey, Action click, bool session = true, bool selection = false)
    {
        var b = new Button { Content = text ?? Loc.T(textKey!), Margin = new Thickness(0, 0, 4, 4), MinWidth = 32, HorizontalContentAlignment = HorizontalAlignment.Center };
        if (tipKey != null) ToolTip.SetTip(b, Loc.T(tipKey));
        b.Click += (_, _) => click();
        if (selection) _needSelection.Add(b);
        else if (session) _needSession.Add(b);
        return b;
    }

    static ListBoxItem Row(RemoteItem i)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        string[] cells = { i.Display, i.SizeText, i.ModifiedText, i.Perms };
        for (int c = 0; c < cells.Length; c++)
            sp.Children.Add(new TextBlock
            {
                Text = cells[c], Width = ColWidths[c], TextTrimming = TextTrimming.CharacterEllipsis,
                FontFamily = c == 3 ? new FontFamily("Cascadia Mono, Consolas, DejaVu Sans Mono, Menlo, monospace") : FontFamily.Default
            });
        return new ListBoxItem { Content = sp, Tag = i, Padding = new Thickness(8, 3) };
    }

    ContextMenu BuildMenu()
    {
        var items = new List<Control>();
        MenuItem Item(string key, Action a)
        {
            var mi = new MenuItem { Header = Loc.T(key) };
            mi.Click += (_, _) => a();
            items.Add(mi);
            return mi;
        }
        var dl = Item("Sftp_Download", () => _ = Download(Selected()));
        var rn = Item("Sftp_Rename", () => _ = Rename());
        var del = Item("Sftp_Delete", () => _ = Delete());
        var perms = Item("Sftp_Perms", () => _ = Permissions());
        items.Add(new Separator());
        var nf = Item("Sftp_NewFolder", () => _ = NewFolder());
        var rf = Item("Sftp_Refresh", () => _ = Navigate(_cwd));
        var m = new ContextMenu { ItemsSource = items };
        m.Opening += (_, _) =>
        {
            bool ok = _fs != null && !_busy;
            int n = _list.SelectedItems?.Count ?? 0;
            dl.IsEnabled = del.IsEnabled = ok && n > 0;
            perms.IsEnabled = ok && n > 0 && _fs?.CanChmod == true;
            perms.IsVisible = _fs?.CanChmod != false;
            rn.IsEnabled = ok && n == 1;
            nf.IsEnabled = rf.IsEnabled = ok;
        };
        return m;
    }

    void List_KeyDown(object? sender, KeyEventArgs e)
    {
        if (_fs == null || _busy) return;
        switch (e.Key)
        {
            case Key.Enter when _list.SelectedItem is ListBoxItem { Tag: RemoteItem i }: _ = Open(i); break;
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
        bool ok = _fs != null && !_busy;
        int n = _list.SelectedItems?.Count ?? 0;
        foreach (var b in _needSession) b.IsEnabled = ok;
        foreach (var b in _needSelection) b.IsEnabled = ok && n > 0;
        _renameBtn.IsEnabled = ok && n == 1;
        _permsBtn.IsVisible = _fs?.CanChmod != false; // not over a VNC server's own file transfer
        _permsBtn.IsEnabled = ok && n > 0 && _fs?.CanChmod == true;
        _pathBox.IsEnabled = ok;
    }

    List<RemoteItem> Selected() =>
        (_list.SelectedItems?.OfType<ListBoxItem>() ?? Enumerable.Empty<ListBoxItem>()).Select(i => i.Tag).OfType<RemoteItem>().ToList();

    void SetStatus(string text, bool error = false)
    {
        _status.Text = text;
        _status.Foreground = error ? Brushes.IndianRed : Brushes.Gray;
    }

    void ShowMessage(string text, bool retry)
    {
        _overlayText.Text = text;
        _retry.IsVisible = retry;
        _overlay.IsVisible = true;
        _list.Items.Clear();
        UpdateButtons();
    }

    Window? Owner => TopLevel.GetTopLevel(this) as Window;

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

    /// <summary>
    /// "Does this remote path exist?", listing each folder only once (uploads of many files). Folders created
    /// during the upload are not in the cache: that is fine, they are created once, in order.
    /// </summary>
    static Func<string, bool> ExistsCache(IRemoteFs fs)
    {
        var cmp = fs is SftpFs ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase; // Windows servers: any case
        var cache = new Dictionary<string, HashSet<string>?>();
        return path =>
        {
            var p = path.TrimEnd('/');
            var i = p.LastIndexOf('/');
            var dir = i <= 0 ? "/" : p[..i];
            if (!cache.TryGetValue(dir, out var names))
            {
                try { names = fs.List(dir).Select(x => x.Name).ToHashSet(cmp); } catch { names = null; }
                cache[dir] = names;
            }
            return names?.Contains(p[(i + 1)..]) ?? false;
        };
    }

    static bool ValidName(string n) => n.Length > 0 && !n.Contains('/') && n != "." && n != "..";

    /// <summary>
    /// A remote name as a local file name: never leaves the target folder and is valid on this system
    /// (no / or \, not "." / "..", on Windows no CON / NUL / COM1… and no dot or space at the end).
    /// </summary>
    static string LocalSafe(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        // No control or invisible direction characters (a name could look like another type of file)
        name = string.Concat(name.Select(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format ? '_' : c));
        name = name.Replace('/', '_').Replace('\\', '_');
        if (OperatingSystem.IsWindows())
        {
            name = name.TrimEnd('.', ' ');
            var stem = name.Split('.')[0].ToUpperInvariant();
            if (stem is "CON" or "PRN" or "AUX" or "NUL" || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3])))
                name = "_" + name;
        }
        return name is "" or "." or ".." ? "_" : name;
    }

    // ---------- background work ----------

    CancellationTokenSource? _cts;
    bool _cancelled;   // the last RunAsync was stopped with the Cancel button

    Task<bool> RunAsync(string status, Action work, bool quiet = false) =>
        RunAsync(status, _ => work(), quiet, cancellable: false);

    async Task<bool> RunAsync(string status, Action<CancellationToken> work, bool quiet = false, bool cancellable = false)
    {
        if (_busy || _fs == null) return false;
        _busy = true;
        _cancelled = false;
        using var cts = new CancellationTokenSource();
        _cts = cts;
        _cancelBtn.IsEnabled = true;
        _cancelBtn.IsVisible = cancellable;
        UpdateButtons();
        SetStatus(status);
        _progress.IsIndeterminate = true;
        _progress.IsVisible = true;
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
            if (_fs?.IsConnected != true) ShowDisconnected(ex.Message);
            return false;
        }
        finally
        {
            _cts = null;
            _cancelBtn.IsVisible = false;
            _busy = false;
            _progress.IsVisible = false;
            UpdateButtons();
        }
    }

    /// <summary>Progress callback for SSH.NET (background thread); updates the UI at most 10x per second.</summary>
    Action<ulong> Progress(string name, long total)
    {
        var sw = Stopwatch.StartNew();
        long last = -1000;
        var transferText = Loc.T("Sftp_Transfer");
        return done =>
        {
            var ms = sw.ElapsedMilliseconds;
            if (ms - last < 100 && (long)done < total) return;
            last = ms;
            Dispatcher.UIThread.Post(() =>
            {
                _progress.IsIndeterminate = total <= 0;
                if (total > 0) _progress.Value = Math.Min(100, 100.0 * done / total);
                _status.Foreground = Brushes.Gray;
                _status.Text = string.Format(transferText, name, FormatSize((long)done), FormatSize(total));
            });
        };
    }

    // ---------- connection ----------

    /// <summary>Connects if not connected yet. Called when the panel is shown.</summary>
    public async void Activate() => await ConnectAsync();

    /// <summary>The open connection (SFTP or the VNC server's file transfer), or null.</summary>
    public IRemoteFs? Fs => _fs?.IsConnected == true ? _fs : null;
    public bool Busy => _busy;

    /// <summary>Connects if not connected yet (waits for a connection already being made). True when connected.</summary>
    public async Task<bool> ConnectAsync()
    {
        while (_connecting && !_disposed) await Task.Delay(100);
        if (_disposed) return false;
        if (_fs?.IsConnected == true) return true;
        if (!_term.CanOpenFiles)
        {
            ShowMessage(Loc.T("Sftp_NotConnected"), retry: true);
            return false;
        }

        _connecting = true;
        ShowMessage(Loc.T("Sftp_Connecting"), retry: false);
        try
        {
            var fs = await Task.Run(() => _term.ConnectFiles());
            if (_disposed) { fs.Dispose(); return false; }
            CloseSession();
            _fs = fs;
            fs.Error += msg => Dispatcher.UIThread.Post(() => { if (ReferenceEquals(_fs, fs)) ShowDisconnected(msg); });
            _home = fs.Home;
            _plainWarn.IsVisible = !fs.IsEncrypted;
            _overlay.IsVisible = false;
            await Navigate(_home);
            return true;
        }
        catch (Exception ex)
        {
            ShowMessage(ex is NotSupportedException ? ex.Message : Loc.T("Sftp_ConnectFailed", ex.Message), retry: true);
            return false;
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
        var c = _fs;
        _fs = null;
        _plainWarn.IsVisible = false;
        try { c?.Dispose(); } catch { }
    }

    /// <summary>
    /// Reads the folder again in the background (only while shown and idle); the list is rebuilt only
    /// when something changed, keeping the selection and the scroll position. Errors stay silent.
    /// </summary>
    async Task AutoRefresh()
    {
        if (!AppData.Settings.SftpAutoRefresh || _autoBusy || _busy || _disposed || !IsEffectivelyVisible) return;
        // Over a VNC server's own file transfer only every 15 s: listing there holds up the server's picture updates
        if (_fs is not SftpFs && DateTime.UtcNow - _lastAuto < TimeSpan.FromSeconds(15)) return;
        _lastAuto = DateTime.UtcNow;
        var fs = _fs;
        if (fs == null) return;
        var path = _cwd;
        List<RemoteItem> items;
        _autoBusy = true;
        try
        {
            items = await Task.Run(() => fs.List(path)
                .OrderByDescending(i => i.IsDir)
                .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                .ToList());
        }
        catch { return; } // the next manual action shows a real error
        finally { _autoBusy = false; }

        if (_busy || _disposed || !ReferenceEquals(fs, _fs) || path != _cwd) return;
        var sig = Signature(items);
        if (sig == _sig) return;
        _sig = sig;

        var selected = Selected().Select(i => i.Name).ToHashSet();
        var scroll = _list.FindDescendantOfType<ScrollViewer>();
        var offset = scroll?.Offset;
        _list.Items.Clear();
        foreach (var i in items)
        {
            var row = Row(i);
            _list.Items.Add(row);
            if (selected.Contains(i.Name)) row.IsSelected = true;
        }
        if (scroll != null && offset is { } o)
            Dispatcher.UIThread.Post(() => scroll.Offset = o, DispatcherPriority.Background);
        UpdateButtons();
    }

    public void Dispose()
    {
        _autoTimer.Stop();
        _disposed = true;
        CloseSession();
    }

    // ---------- operations ----------

    async Task<bool> Navigate(string path, bool quiet = false)
    {
        var fs = _fs;
        if (fs == null) return false;
        List<RemoteItem> items = new();
        var ok = await RunAsync(Loc.T("Sftp_Loading"), () =>
        {
            items = fs.List(path)
                .OrderByDescending(i => i.IsDir)
                .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }, quiet);
        if (!ok) return false;

        _cwd = path.Length > 1 ? path.TrimEnd('/') : path;
        _pathBox.Text = _cwd;
        _sig = Signature(items);
        _list.Items.Clear();
        foreach (var i in items) _list.Items.Add(Row(i));
        if (_list.ItemCount > 0) _list.ScrollIntoView(0);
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
        if (Owner is not { } w) return;
        var files = await w.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = true, Title = Loc.T("Sftp_UploadTitle", _cwd) });
        var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count > 0) await Upload(paths);
    }

    async Task UploadFolderDialog()
    {
        if (Owner is not { } w) return;
        var folders = await w.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = true, Title = Loc.T("Sftp_UploadTitle", _cwd) });
        var paths = folders.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count > 0) await Upload(paths);
    }

    /// <summary>Uploads files and whole folders (recursively) into the current remote folder.</summary>
    async Task Upload(IReadOnlyList<string> localPaths)
    {
        var fs = _fs;
        if (fs == null) return;
        var tops = localPaths.Select(p => p.TrimEnd('\\', '/'))
                             .Where(p => File.Exists(p) || Directory.Exists(p))
                             .ToList();
        if (tops.Count == 0) return;
        var cwd = _cwd;

        var existing = new List<string>();
        if (!await RunAsync(Loc.T("Sftp_Checking"), () =>
            {
                var exists = ExistsCache(fs);
                existing = tops.Select(p => Path.GetFileName(p)).Where(n => exists(Join(cwd, n))).ToList();
            }))
            return;

        bool overwrite = true;
        if (existing.Count > 0)
        {
            var r = await Dialogs.YesNoCancel("SFTP", Loc.T("Sftp_OverwriteQ", existing.Count, Names(existing)), Owner);
            if (r == null) return;
            overwrite = r.Value;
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
            var exists = ExistsCache(fs);
            foreach (var d in dirs)
            {
                ct.ThrowIfCancellationRequested();
                if (!exists(d)) fs.CreateDirectory(d);
            }

            // 3. Files.
            for (int k = 0; k < plan.Count; k++)
            {
                ct.ThrowIfCancellationRequested();
                var (local, remote, size) = plan[k];
                if (!overwrite && exists(remote)) { skipped++; continue; }
                var label = $"{Path.GetFileName(local)} ({k + 1}/{plan.Count})";
                using var s = new CancelStream(File.OpenRead(local), ct);
                try
                {
                    fs.Upload(s, remote, Progress(label, size));
                }
                catch (Exception) when (ct.IsCancellationRequested)
                {
                    try { fs.DeleteFile(remote); } catch { } // no half file left on the server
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

    /// <summary>
    /// Files dropped on a VNC picture (read from the page piece by piece): opens <paramref name="folder"/>
    /// and uploads them into it. Folders and file paths are relative ("a/b.txt"), parent folders first.
    /// </summary>
    public async Task UploadDropped(string folder, List<string> dirs, List<(string Rel, long Size, Func<Stream> Open)> files)
    {
        var fs = _fs;
        if (fs == null || files.Count + dirs.Count == 0) return;
        if (!await Navigate(folder)) return;
        var cwd = _cwd;
        var tops = dirs.Select(d => d.Split('/')[0]).Concat(files.Select(f => f.Rel.Split('/')[0])).Distinct().ToList();

        var existing = new List<string>();
        if (!await RunAsync(Loc.T("Sftp_Checking"), () =>
            {
                var exists = ExistsCache(fs);
                existing = tops.Where(n => exists(Join(cwd, n))).ToList();
            }))
            return;
        bool overwrite = true;
        if (existing.Count > 0)
        {
            var r = await Dialogs.YesNoCancel(Loc.T("Vnc_Files"), Loc.T("Sftp_OverwriteQ", existing.Count, Names(existing)), Owner);
            if (r == null) return;
            overwrite = r.Value;
        }

        int done = 0, skipped = 0;
        var ok = await RunAsync(Loc.T("Sftp_Uploading"), ct =>
        {
            var exists = ExistsCache(fs);
            foreach (var d in dirs)
            {
                ct.ThrowIfCancellationRequested();
                var rd = Join(cwd, d);
                if (!exists(rd)) fs.CreateDirectory(rd);
            }
            for (int k = 0; k < files.Count; k++)
            {
                ct.ThrowIfCancellationRequested();
                var (rel, size, open) = files[k];
                var remote = Join(cwd, rel);
                if (!overwrite && exists(remote)) { skipped++; continue; }
                var label = $"{Path.GetFileName(rel)} ({k + 1}/{files.Count})";
                using var s = new CancelStream(open(), ct);
                try
                {
                    fs.Upload(s, remote, Progress(label, size));
                }
                catch (Exception) when (ct.IsCancellationRequested)
                {
                    try { fs.DeleteFile(remote); } catch { } // no half file left on the server
                    throw;
                }
                done++;
            }
        }, cancellable: true);

        bool cancelled = _cancelled;
        var err = ok || cancelled ? null : _status.Text;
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
        var fs = _fs;
        if (fs == null || items.Count == 0 || Owner is not { } owner) return;

        string? singleTarget = null, folder = null;
        bool overwrite = true;
        if (items.Count == 1 && !items[0].IsDir)
        {
            var f = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                SuggestedFileName = LocalSafe(items[0].Name),
                Title = Loc.T("Sftp_DownloadTitle"),
                ShowOverwritePrompt = true
            });
            singleTarget = f?.TryGetLocalPath();
            if (singleTarget == null) return;
        }
        else
        {
            var picked = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = Loc.T("Sftp_DownloadTitle") });
            folder = picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
            if (folder == null) return;
            var target = folder;
            var exists = items.Select(i => LocalSafe(i.Name))
                              .Where(n => File.Exists(Path.Combine(target, n)) || Directory.Exists(Path.Combine(target, n)))
                              .ToList();
            if (exists.Count > 0)
            {
                var r = await Dialogs.YesNoCancel("SFTP", Loc.T("Sftp_LocalOverwriteQ", exists.Count, Names(exists)), owner);
                if (r == null) return;
                overwrite = r.Value;
            }
        }

        int done = 0, skipped = 0, links = 0;
        var limits = (Deep: Loc.T("Sftp_TooDeep"), Many: Loc.T("Sftp_TooMany")); // read on the UI thread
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
                    if (i.IsDir) PlanRemoteDir(fs, i.FullName, local, dirs, plan, ref links, ct, 0, limits);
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
                    using (var outStream = new CancelStream(File.Create(tmp), ct))
                        fs.Download(remote, outStream, Progress(label, size));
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

        var targetDir = singleTarget != null ? Path.GetDirectoryName(singleTarget) : folder;
        if (ok)
            SetStatus(Loc.T("Sftp_DownloadDone", done, targetDir ?? "")
                      + (skipped > 0 ? " " + Loc.T("Sftp_Skipped", skipped) : "")
                      + (links > 0 ? " " + Loc.T("Sftp_LinksSkipped", links) : ""));
        else if (_cancelled) SetStatus(Loc.T("Sftp_CancelledDone", done));
    }

    /// <summary>
    /// Lists a remote folder for downloading, recursively. Links are skipped (they can point outside or loop
    /// back); because a server may not say what a link is (VNC file transfer, Windows junctions) there are
    /// limits too: at most 40 folders deep and 200 000 entries.
    /// </summary>
    static void PlanRemoteDir(IRemoteFs fs, string remote, string local, List<string> dirs,
                              List<(string Remote, string Local, long Size)> plan, ref int links, CancellationToken ct,
                              int depth, (string Deep, string Many) limits)
    {
        ct.ThrowIfCancellationRequested();
        if (depth > 40) throw new InvalidOperationException(string.Format(limits.Deep, remote));
        if (dirs.Count + plan.Count > 200_000) throw new InvalidOperationException(limits.Many);
        dirs.Add(local);
        foreach (var f in fs.List(remote))
        {
            if (f.IsLink) { links++; continue; }
            var lp = Path.Combine(local, LocalSafe(f.Name));
            if (f.IsDir) PlanRemoteDir(fs, f.FullName, lp, dirs, plan, ref links, ct, depth + 1, limits);
            else plan.Add((f.FullName, lp, f.Length));
        }
    }

    /// <summary>
    /// chmod for the selected items (SFTP). Folders can take the change into everything inside, with their own
    /// setting for folders and for files. Links are skipped (chmod would change what they point to).
    /// </summary>
    async Task Permissions()
    {
        var fs = _fs;
        if (fs == null || !fs.CanChmod || Owner is not { } owner) return;
        var items = Selected().Where(i => !i.IsLink).ToList();
        if (items.Count == 0) return;
        var dirs = items.Where(i => i.IsDir).ToList();
        var files = items.Where(i => !i.IsDir).ToList();
        int dirMode = dirs.Count > 0 && dirs[0].Mode >= 0 ? dirs[0].Mode : 493;                 // 755
        int fileMode = files.Count > 0 && files[0].Mode >= 0 ? files[0].Mode : dirMode & ~73;    // without x: 644

        var choice = await PermissionsDialog.Ask(owner, Loc.T("Perm_What", items.Count, Names(items.Select(i => i.Display))),
                                                 dirMode, fileMode, dirs.Count > 0, files.Count > 0);
        if (choice == null) return;

        var limits = (Deep: Loc.T("Sftp_TooDeep"), Many: Loc.T("Sftp_TooMany")); // read on the UI thread
        int count = 0;
        var cwd = _cwd;
        var ok = await RunAsync(Loc.T("Sftp_Chmod"), ct =>
        {
            // A folder whose new rights lock its owner out (no read or no enter) is set after its content
            bool openAfter = (choice.DirMode & 320) == 320; // owner r + x
            void Dir(string path, int depth)
            {
                ct.ThrowIfCancellationRequested();
                if (depth > 40) throw new InvalidOperationException(string.Format(limits.Deep, path));
                if (openAfter) { fs.Chmod(path, choice.DirMode); count++; }
                if (choice.Recursive)
                    foreach (var f in fs.List(path))
                    {
                        ct.ThrowIfCancellationRequested();
                        if (f.IsLink) continue;
                        if (f.IsDir) Dir(f.FullName, depth + 1);
                        else { fs.Chmod(f.FullName, choice.FileMode); count++; }
                        if (count > 200_000) throw new InvalidOperationException(limits.Many);
                    }
                if (!openAfter) { fs.Chmod(path, choice.DirMode); count++; }
            }
            foreach (var i in items)
            {
                if (i.IsDir) Dir(i.FullName, 0);
                else { fs.Chmod(i.FullName, choice.FileMode); count++; }
            }
        }, cancellable: true);
        bool cancelled = _cancelled;
        var err = ok || cancelled ? null : _status.Text;
        await Navigate(cwd);
        if (ok) SetStatus(Loc.T("Sftp_ChmodDone", count));
        else if (cancelled) SetStatus(Loc.T("Sftp_ChmodCancelled", count));
        else if (err != null) SetStatus(err, error: true);
    }

    async Task NewFolder()
    {
        var fs = _fs;
        if (fs == null) return;
        var r = await Dialogs.Prompt("SFTP", Loc.T("Sftp_NewFolderName"), owner: Owner);
        if (r == null) return;
        var name = r.Trim();
        if (!ValidName(name)) { await Dialogs.Message("SFTP", Loc.T("Sftp_BadName"), Owner); return; }
        var cwd = _cwd;
        if (await RunAsync(Loc.T("Sftp_Working"), () => fs.CreateDirectory(Join(cwd, name))))
            await Navigate(cwd);
    }

    async Task Rename()
    {
        var fs = _fs;
        var sel = Selected();
        if (fs == null || sel.Count != 1) return;
        var item = sel[0];
        var r = await Dialogs.Prompt("SFTP", Loc.T("Sftp_RenameTo"), initial: item.Name, owner: Owner);
        if (r == null) return;
        var name = r.Trim();
        if (name == item.Name) return;
        if (!ValidName(name)) { await Dialogs.Message("SFTP", Loc.T("Sftp_BadName"), Owner); return; }
        var cwd = _cwd;
        if (await RunAsync(Loc.T("Sftp_Working"), () => fs.Rename(item.FullName, Join(cwd, name))))
            await Navigate(cwd);
    }

    async Task Delete()
    {
        var fs = _fs;
        var items = Selected();
        if (fs == null || items.Count == 0) return;
        if (!await Dialogs.Confirm("SFTP", Loc.T("Sftp_DeleteQ", Names(items.Select(i => i.Display))), warning: true, owner: Owner))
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
                    if (fs.List(i.FullName).Count > 0)
                        throw new InvalidOperationException(string.Format(notEmpty, i.Name));
                    fs.DeleteDirectory(i.FullName);
                }
                else fs.DeleteFile(i.FullName);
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
