using System.IO;
using System.Text.RegularExpressions;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Renci.SshNet;
using Renci.SshNet.Common;
using SshDeck.Models;
using SshDeck.Services;
using SshDeck.Views;

namespace SshDeck.Terminal;

public enum TabState { Connecting, Connected, Disconnected }

/// <summary>
/// The content of one tab: an xterm.js terminal (inside WebView2) wired to an SSH shell.
/// </summary>
public sealed class TerminalView : Grid, IDisposable
{
    public SessionEntry Session { get; }
    public TabState State { get; private set; } = TabState.Connecting;
    public event Action? StateChanged;

    /// <summary>Text the user sent to this tab (keys, paste, pinned command). Used to mirror it in broadcast mode.</summary>
    public event Action<TerminalView, string>? UserInput;

    /// <summary>An app shortcut pressed in the terminal (nexttab, close, quick, ...).</summary>
    public event Action<string>? Shortcut;

    /// <summary>Ctrl+Shift+B pressed in the terminal.</summary>
    public event Action? BroadcastToggleRequested;

    /// <summary>Takes part in broadcast typing (the checkbox on the tab).</summary>
    public bool InBroadcast { get; set; }

    readonly WebView2 _web = new();
    ITerminalConnection? _conn;
    bool _ready;
    bool _disposed;
    readonly HashSet<Guid> _forcePasswordPrompt = new(); // sessions whose saved password failed
    uint _cols = 120, _rows = 30;

    // Output batching: SSH data arrives on a background thread in many small pieces.
    readonly StringBuilder _pending = new();
    bool _flushScheduled;

    // Credentials of the last successful login, reused by the file panel (SFTP) of this tab.
    // Kept in memory only while the tab is open.
    (List<JumpHop> Jumps, string User, string? Password, PrivateKeyFile? Key)? _creds;

    // File panel on the right side of the tab
    SftpPanel? _files;
    readonly ColumnDefinition _splitCol = new() { Width = new GridLength(0) };
    readonly ColumnDefinition _filesCol = new() { Width = new GridLength(0) };
    readonly GridSplitter _splitter = new() { Width = 5, HorizontalAlignment = HorizontalAlignment.Stretch, Background = System.Windows.Media.Brushes.Transparent, Visibility = Visibility.Collapsed };
    double _filesWidth = 460;

    public TerminalView(SessionEntry session)
    {
        Session = session;
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 200 });
        ColumnDefinitions.Add(_splitCol);
        ColumnDefinitions.Add(_filesCol);
        _area.Children.Add(_web);       // the terminal (and the split pane, if any) live in _area
        Children.Add(_area);
        _focusedPane = this;
        Focused += () => SetFocusedPane(this);
        SetColumn(_splitter, 1);
        Children.Add(_splitter);
        SetWebBackground();
        Theme.Changed += OnThemeChanged;
    }

    void SetWebBackground()
    {
        var (r, g, b) = TerminalSchemes.Rgb(TerminalSchemes.Effective().Background);
        _web.DefaultBackgroundColor = System.Drawing.Color.FromArgb(r, g, b);
    }

    void OnThemeChanged() => ApplyAppearance(); // the "auto" scheme follows light/dark mode

    /// <summary>Sends font, colors and cursor from the settings to the terminal page.</summary>
    public void ApplyAppearance()
    {
        var st = AppData.Settings;
        var sch = TerminalSchemes.Effective();
        SetWebBackground();
        PostJson(new { t = "theme", dark = sch.Dark, theme = sch.Colors });
        PostJson(new { t = "font", size = st.FontSize, family = st.TerminalFont });
        PostJson(new { t = "cursor", style = st.CursorStyle, blink = st.CursorBlink });
        _pane?.ApplyAppearance();
    }

    Window? Owner => Window.GetWindow(this) ?? Application.Current.MainWindow;

    public async Task InitAsync()
    {
        await _web.EnsureCoreWebView2Async(App.WebEnvironment);
        var s = _web.CoreWebView2.Settings;
        s.AreDefaultContextMenusEnabled = false;
        s.AreDevToolsEnabled = false;
        s.IsZoomControlEnabled = false;
        s.AreBrowserAcceleratorKeysEnabled = false; // Ctrl+R, Ctrl+F, F5... go to the terminal
        s.IsStatusBarEnabled = false;
        s.IsBuiltInErrorPageEnabled = false;
        _web.CoreWebView2.WebMessageReceived += OnWebMessage;
        _web.NavigateToString(App.TerminalHtml);
    }

    // ---------- messages from the terminal page ----------

    void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        using var doc = JsonDocument.Parse(e.WebMessageAsJson);
        var m = doc.RootElement;
        var t = m.GetProperty("t").GetString();
        switch (t)
        {
            case "ready":
                _cols = (uint)m.GetProperty("cols").GetInt32();
                _rows = (uint)m.GetProperty("rows").GetInt32();
                _ready = true;
                ApplyAppearance();
                PostJson(new { t = "labels", search = Loc.T("Term_SearchPh") });
                _ = ConnectAsync();
                break;

            case "in":
                var d = m.GetProperty("d").GetString() ?? "";
                if (State == TabState.Connected)
                {
                    _conn?.Send(d);
                    UserInput?.Invoke(this, d);
                }
                else if (State == TabState.Disconnected)
                {
                    if (d == "\x1b" && _autoCts != null)
                    {
                        CancelAutoReconnect();
                        _autoAttempt = 0;
                        WriteLocal($"\x1b[90m{Loc.T("Auto_Stopped")}\x1b[0m\r\n");
                    }
                    else if (d.Contains('\r'))
                    {
                        CancelAutoReconnect();
                        _autoAttempt = 0;
                        _ = ConnectAsync();
                    }
                }
                break;

            case "resize":
                _cols = (uint)m.GetProperty("cols").GetInt32();
                _rows = (uint)m.GetProperty("rows").GetInt32();
                _conn?.Resize(_cols, _rows);
                break;

            case "copy":
                var c = m.GetProperty("d").GetString();
                if (!string.IsNullOrEmpty(c)) TrySetClipboard(c);
                break;

            case "paste":
                if (State == TabState.Connected && Clipboard.ContainsText())
                {
                    var text = NormalizeNewlines(Clipboard.GetText());
                    _conn?.Send(text);
                    UserInput?.Invoke(this, text);
                }
                break;

            case "focused":
                Focused?.Invoke();
                break;

            case "key":
                Shortcut?.Invoke(m.GetProperty("k").GetString() ?? "");
                break;

            case "bcast":
                BroadcastToggleRequested?.Invoke();
                break;
        }
    }

    static void TrySetClipboard(string text)
    {
        // The clipboard can be briefly locked by another app; retry a few times.
        for (int i = 0; i < 5; i++)
        {
            try { Clipboard.SetText(text); return; }
            catch { Thread.Sleep(30); }
        }
    }

    static string NormalizeNewlines(string s) => s.Replace("\r\n", "\r").Replace('\n', '\r');

    // ---------- connect ----------

    /// <param name="reuseCreds">Auto-reconnect: use the credentials of the last successful login, no dialogs.</param>
    async Task ConnectAsync(bool reuseCreds = false)
    {
        if (_disposed || !_ready || State == TabState.Connected || (State == TabState.Connecting && _conn != null)) return;
        SetState(TabState.Connecting);

        if (Session.IsSerial) { await ConnectSerialAsync(); return; }

        var owner = Owner;
        List<JumpHop> jumps;
        string user;
        string? password;
        PrivateKeyFile? key;

        if (reuseCreds && _creds is { } saved)
        {
            (jumps, user, password, key) = saved;
        }
        else
        {
            var chain = BuildJumpChain(out var chainError);
            if (chain == null) { Disconnected(chainError); return; }

            // Collect credentials up front (dialogs on the UI thread), outermost jump host first.
            jumps = new List<JumpHop>();
            foreach (var js in chain)
            {
                var c = PrepareHop(js, owner);
                if (c == null) { Disconnected(Loc.T("Conn_Cancelled")); return; }
                jumps.Add(new JumpHop(js, c.Value.User, c.Value.Password, c.Value.Key));
            }
            var target = PrepareHop(Session, owner);
            if (target == null) { Disconnected(Loc.T("Conn_Cancelled")); return; }
            (user, password, key) = target.Value;
        }

        var via = jumps.Count > 0 ? " " + Loc.T("Conn_Via", string.Join(" → ", jumps.Select(j => j.Session.Name))) : "";
        WriteLocal($"\x1b[90m{Loc.T("Conn_Connecting", $"{user}@{Session.Host}:{Session.Port}{via}")}\x1b[0m\r\n");

        var conn = new SshConnection(Session, user)
        {
            VerifyHostKey = HostKeyVerifier.Verify,
            AskPrompt = (hop, prompt, echo) => Dispatcher.Invoke(() =>
                PromptDialog.Ask(Owner, hop, prompt, secret: !echo)?.Value)
        };
        conn.Jumps.AddRange(jumps);
        conn.KeepAlive = KeepAliveOf(Session);
        conn.Output += OnOutput;
        // err == null: normal logout (exit) – no automatic reconnect then.
        conn.Closed += err => Dispatcher.BeginInvoke(() => { if (ReferenceEquals(_conn, conn)) Disconnected(err, retry: err != null); });

        _conn?.Dispose();
        _conn = conn;

        try
        {
            uint cols = _cols, rows = _rows;
            await Task.Run(() => conn.Connect(password, key, cols, rows));
            if (_disposed) { conn.Dispose(); return; }
            _forcePasswordPrompt.Clear();
            _creds = (jumps, user, password, key);
            SetState(TabState.Connected);
            conn.Resize(_cols, _rows); // in case the tab was resized while connecting
            StartTunnels(conn);
            _autoAttempt = 0;
            if (Session.LogToFile && !IsLogging) StartLog();
            else if (IsLogging) LogLine(Loc.T("Log_Reconnected", DateTime.Now));
            _ = SendStartupCommandAsync(conn);
            Focus();
        }
        catch (SshAuthenticationException ex)
        {
            var hop = conn.CurrentHop ?? Session;
            _forcePasswordPrompt.Add(hop.Id); // a saved password may be outdated: ask next time
            Disconnected(HopPrefix(hop) + Loc.T("Conn_AuthFailed") + " " + ex.Message);
        }
        catch (SshConnectionException ex) when (ex.Message.Contains("Key exchange negotiation failed", StringComparison.OrdinalIgnoreCase)
                                                 || ex.DisconnectReason == Renci.SshNet.Messages.Transport.DisconnectReason.HostKeyNotVerifiable)
        {
            Disconnected(HopPrefix(conn.CurrentHop ?? Session) + Loc.T("Conn_HostKeyRejected"));
        }
        catch (Exception ex)
        {
            // While auto-reconnecting (network still down) keep trying.
            Disconnected(HopPrefix(conn.CurrentHop ?? Session) + ex.Message, retry: _autoAttempt > 0);
        }
    }

    async Task ConnectSerialAsync()
    {
        var s = Session;
        var parity = s.Parity.ToString()[0];
        var stop = s.StopBits switch { System.IO.Ports.StopBits.Two => "2", System.IO.Ports.StopBits.OnePointFive => "1.5", _ => "1" };
        WriteLocal($"\x1b[90m{Loc.T("Serial_Opening", s.ComPort, $"{s.BaudRate} {s.DataBits}{parity}{stop}")}\x1b[0m\r\n");

        var sc = new SerialConnection(s, Loc.T("Serial_Gone", s.ComPort));
        sc.Output += OnOutput;
        sc.Closed += err => Dispatcher.BeginInvoke(() => { if (ReferenceEquals(_conn, sc)) Disconnected(err, retry: err != null); });
        _conn?.Dispose();
        _conn = sc;

        try
        {
            await Task.Run(sc.Open);
            if (_disposed) { sc.Dispose(); return; }
            SetState(TabState.Connected);
            _autoAttempt = 0;
            if (s.LogToFile && !IsLogging) StartLog();
            else if (IsLogging) LogLine(Loc.T("Log_Reconnected", DateTime.Now));
            WriteLocal($"\x1b[90m{Loc.T("Serial_Opened")}\x1b[0m\r\n");
            _ = SendStartupCommandAsync(sc);
            Focus();
        }
        catch (UnauthorizedAccessException)
        {
            Disconnected(Loc.T("Serial_Busy", s.ComPort), retry: _autoAttempt > 0);
        }
        catch (Exception ex)
        {
            // Port missing (cable unplugged) while auto-reconnecting: keep trying.
            Disconnected(Loc.T("Serial_Error", s.ComPort, ex.Message), retry: _autoAttempt > 0);
        }
    }

    /// <summary>Serial tabs only: sends a BREAK signal.</summary>
    public void SendBreak()
    {
        if (_conn is SerialConnection sc && State == TabState.Connected)
        {
            Task.Run(sc.SendBreak);
            WriteLocal($"\x1b[90m[BREAK]\x1b[0m");
        }
    }

    static TimeSpan KeepAliveOf(SessionEntry s) =>
        s.KeepAliveSeconds > 0 ? TimeSpan.FromSeconds(s.KeepAliveSeconds) : Timeout.InfiniteTimeSpan;

    async Task SendStartupCommandAsync(ITerminalConnection conn)
    {
        var cmd = Session.StartupCommand;
        if (string.IsNullOrWhiteSpace(cmd)) return;
        await Task.Delay(400); // let the prompt appear first
        if (ReferenceEquals(_conn, conn) && State == TabState.Connected)
            conn.Send(NormalizeNewlines(cmd.TrimEnd()) + "\r");
    }

    readonly Dictionary<TunnelEntry, DateTime> _tunnelErrorShown = new();

    void StartTunnels(SshConnection conn)
    {
        var list = Session.Tunnels.Where(t => t.IsValid).ToList();
        if (list.Count == 0) return;

        var results = conn.StartTunnels(list, (t, msg) => Dispatcher.InvokeAsync(() =>
        {
            // A refused connection repeats every time the client retries: show it at most every 10 seconds.
            if (_tunnelErrorShown.TryGetValue(t, out var last) && DateTime.Now - last < TimeSpan.FromSeconds(10)) return;
            _tunnelErrorShown[t] = DateTime.Now;
            WriteLocal($"\r\n\x1b[33m⇄ {t}: {msg}\x1b[0m\r\n");
        }));

        foreach (var (t, err) in results)
        {
            if (err == null)
                WriteLocal($"\x1b[90m⇄ {Loc.T("Tunnel_Started", t)}\x1b[0m\r\n");
            else
            {
                var why = err is System.Net.Sockets.SocketException { SocketErrorCode: System.Net.Sockets.SocketError.AddressAlreadyInUse }
                    ? Loc.T("Tunnel_PortBusy", t.LocalPort)
                    : err.Message;
                WriteLocal($"\x1b[31m⇄ {Loc.T("Tunnel_Failed", t)} {why}\x1b[0m\r\n");
            }
        }
    }

    /// <summary>"Guinness: " when the error happened on a jump host, empty for the target.</summary>
    string HopPrefix(SessionEntry hop) => hop.Id == Session.Id ? "" : hop.Name + ": ";

    /// <summary>Jump hosts for this session, outermost first. Null (with error) if one is missing or there is a loop.</summary>
    List<SessionEntry>? BuildJumpChain(out string? error)
    {
        error = null;
        var chain = new List<SessionEntry>();
        var seen = new HashSet<Guid> { Session.Id };
        var cur = Session;
        while (cur.JumpSessionId is Guid jid)
        {
            var j = AppData.Sessions.FirstOrDefault(x => x.Id == jid);
            if (j == null) { error = Loc.T("Jump_NotFound", cur.Name); return null; }
            if (!seen.Add(j.Id) || chain.Count >= 5) { error = Loc.T("Jump_Loop"); return null; }
            chain.Insert(0, j);
            cur = j;
        }
        return chain;
    }

    /// <summary>User name, password or key for one hop. Asks when needed. Null if cancelled.</summary>
    (string User, string? Password, PrivateKeyFile? Key)? PrepareHop(SessionEntry s, Window? owner)
    {
        var user = s.User;
        if (string.IsNullOrWhiteSpace(user))
        {
            var r = PromptDialog.Ask(owner, s.Name, Loc.T("Conn_LoginAs"), initial: Environment.UserName.ToLowerInvariant());
            if (r == null) return null;
            user = r.Value.Value.Trim();
        }

        if (s.Auth == AuthKind.Password)
        {
            var password = _forcePasswordPrompt.Contains(s.Id) ? null : Secrets.Unprotect(s.ProtectedPassword);
            if (password == null)
            {
                var r = PromptDialog.Ask(owner, s.Name, Loc.T("Conn_PasswordFor", $"{user}@{s.Host}"),
                    secret: true, rememberLabel: Loc.T("Conn_RememberPassword"));
                if (r == null) return null;
                password = r.Value.Value;
                if (r.Value.Remember) SaveSecret(s, x => x.ProtectedPassword = Secrets.Protect(password));
            }
            return (user, password, null);
        }

        var key = LoadKey(s, owner);
        return key == null ? null : (user, null, key);
    }

    PrivateKeyFile? LoadKey(SessionEntry session, Window? owner)
    {
        var path = Environment.ExpandEnvironmentVariables(session.KeyPath ?? "");
        if (!File.Exists(path))
        {
            WriteLocal($"\x1b[31m{Loc.T("Conn_KeyNotFound", path)}\x1b[0m\r\n");
            var chosen = KeyPathDialog.Ask(owner, new[] { session.Name }, session.KeyPath);
            if (chosen == null) return null;
            SaveSecret(session, x => x.KeyPath = chosen); // remembered for next time
            path = Environment.ExpandEnvironmentVariables(chosen);
        }

        var saved = Secrets.Unprotect(session.ProtectedKeyPassphrase);
        try
        {
            return saved != null ? new PrivateKeyFile(path, saved) : new PrivateKeyFile(path);
        }
        catch (Exception ex) when (ex is SshPassPhraseNullOrEmptyException || saved != null)
        {
            // Encrypted key (or saved passphrase is wrong): ask.
            var r = PromptDialog.Ask(owner, session.Name, Loc.T("Conn_KeyPassphrase", Path.GetFileName(path)),
                secret: true, rememberLabel: Loc.T("Conn_RememberPassword"));
            if (r == null) return null;
            try
            {
                var k = new PrivateKeyFile(path, r.Value.Value);
                if (r.Value.Remember) SaveSecret(session, x => x.ProtectedKeyPassphrase = Secrets.Protect(r.Value.Value));
                return k;
            }
            catch (Exception ex2)
            {
                WriteLocal($"\x1b[31m{ex2.Message}\x1b[0m\r\n");
                return null;
            }
        }
        catch (Exception ex)
        {
            WriteLocal($"\x1b[31m{Loc.T("Conn_KeyError")} {ex.Message}\x1b[0m\r\n");
            return null;
        }
    }

    /// <summary>Updates a session and its saved copy (found by Id) and writes sessions.json.</summary>
    static void SaveSecret(SessionEntry session, Action<SessionEntry> apply)
    {
        apply(session);
        var stored = AppData.Sessions.FirstOrDefault(s => s.Id == session.Id);
        if (stored != null && !ReferenceEquals(stored, session)) apply(stored);
        AppData.SaveSessions();
    }

    void Disconnected(string? reason, bool retry = false)
    {
        if (_disposed) return;
        _conn?.Dispose();
        _conn = null;
        var msg = string.IsNullOrWhiteSpace(reason) ? Loc.T("Conn_Closed") : reason;
        if (IsLogging) LogLine($"[{msg}]");
        SetState(TabState.Disconnected);

        // Dropped connection (not a logout, not a wrong password): try again by itself, waiting longer each time.
        if (retry && Session.AutoReconnect && (_creds != null || Session.IsSerial) && _autoAttempt < MaxAutoAttempts)
        {
            var delay = Math.Min(60, 5 << Math.Min(_autoAttempt, 4)); // 5, 10, 20, 40, 60, 60 … s
            WriteLocal($"\r\n\x1b[33m[{msg}]\x1b[0m\r\n\x1b[90m{Loc.T("Auto_Waiting", delay, _autoAttempt + 1, MaxAutoAttempts)}\x1b[0m\r\n");
            _ = AutoReconnectAsync(delay);
            return;
        }
        bool gaveUp = retry && Session.AutoReconnect && _autoAttempt >= MaxAutoAttempts;
        _autoAttempt = 0;
        WriteLocal($"\r\n\x1b[33m[{msg}]\x1b[0m\r\n");
        if (gaveUp) WriteLocal($"\x1b[90m{Loc.T("Auto_GaveUp")}\x1b[0m\r\n");
        WriteLocal($"\x1b[90m{Loc.T("Conn_PressEnter")}\x1b[0m\r\n");
    }

    // ---------- automatic reconnect ----------

    const int MaxAutoAttempts = 10;
    int _autoAttempt;
    CancellationTokenSource? _autoCts;

    async Task AutoReconnectAsync(int seconds)
    {
        CancelAutoReconnect();
        var cts = new CancellationTokenSource();
        _autoCts = cts;
        try { await Task.Delay(TimeSpan.FromSeconds(seconds), cts.Token); }
        catch (TaskCanceledException) { return; }
        finally { if (ReferenceEquals(_autoCts, cts)) _autoCts = null; cts.Dispose(); }

        if (_disposed || State != TabState.Disconnected) return;
        _autoAttempt++;
        await ConnectAsync(reuseCreds: true);
    }

    void CancelAutoReconnect()
    {
        try { _autoCts?.Cancel(); } catch { }
        _autoCts = null;
    }

    // ---------- session log ----------

    StreamWriter? _log;
    readonly object _logLock = new();
    public string? LogPath { get; private set; }
    public bool IsLogging { get { lock (_logLock) return _log != null; } }

    public static string LogFolder =>
        string.IsNullOrWhiteSpace(AppData.Settings.LogFolder)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), AppInfo.FolderName, "Logs")
            : Environment.ExpandEnvironmentVariables(AppData.Settings.LogFolder);

    // Terminal control sequences (colors, cursor moves, window titles) – not wanted in a readable log.
    static readonly Regex AnsiSeq = new(@"\x1B(?:\[[0-?]*[ -/]*[@-~]|\][^\x07\x1B]*(?:\x07|\x1B\\)|[PX^_][^\x1B]*\x1B\\|[@-Z\\-_])", RegexOptions.Compiled);
    static readonly Regex OtherControl = new(@"[\x00-\x08\x0B-\x1F\x7F]", RegexOptions.Compiled);

    public void StartLog()
    {
        if (IsLogging) return;
        try
        {
            Directory.CreateDirectory(LogFolder);
            var bad = Path.GetInvalidFileNameChars();
            var safe = string.Concat(Session.Name.Select(c => bad.Contains(c) ? '_' : c));
            var path = Path.Combine(LogFolder, $"{safe}_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.log");
            var w = new StreamWriter(path, append: true, new UTF8Encoding(true)) { AutoFlush = true };
            w.WriteLine($"=== {AppInfo.Name} – {Session.Name} ({Session.User}@{Session.Host}:{Session.Port}) – {DateTime.Now:yyyy-MM-dd HH:mm:ss} ===");
            LogPath = path;
            lock (_logLock) _log = w;
            WriteLocal($"\x1b[90m{Loc.T("Log_Started", path)}\x1b[0m\r\n");
        }
        catch (Exception ex)
        {
            WriteLocal($"\x1b[31m{Loc.T("Log_Failed", ex.Message)}\x1b[0m\r\n");
        }
    }

    public void StopLog()
    {
        StreamWriter? w;
        lock (_logLock) { w = _log; _log = null; }
        if (w == null) return;
        try { w.WriteLine(); w.WriteLine($"=== {DateTime.Now:yyyy-MM-dd HH:mm:ss} ==="); w.Dispose(); } catch { }
        if (!_disposed) WriteLocal($"\r\n\x1b[90m{Loc.T("Log_Stopped", LogPath ?? "")}\x1b[0m\r\n");
    }

    void LogLine(string line)
    {
        lock (_logLock)
        {
            try { _log?.WriteLine(); _log?.WriteLine(line); } catch { }
        }
    }

    void LogOutput(string text)
    {
        lock (_logLock)
        {
            if (_log == null) return;
            var clean = AnsiSeq.Replace(text, "").Replace("\r\n", "\n").Replace("\r", "");
            clean = OtherControl.Replace(clean, "").Replace("\n", Environment.NewLine);
            try { _log.Write(clean); } catch { }
        }
    }

    // ---------- search ----------

    public void OpenSearch()
    {
        _web.Focus();
        PostJson(new { t = "search" });
    }

    void SetState(TabState s)
    {
        State = s;
        StateChanged?.Invoke();
        if (s == TabState.Connected && FilesVisible) _files!.Activate();
    }

    // ---------- file panel (SFTP) ----------

    public bool FilesVisible => _files?.Visibility == Visibility.Visible;

    /// <summary>True once the terminal has logged in (the file panel reuses those credentials).</summary>
    public bool CanOpenSftp => _creds != null && !_disposed;

    public void ToggleFiles()
    {
        if (Session.IsSerial)
        {
            MessageBox.Show(Owner ?? Application.Current.MainWindow!, Loc.T("Serial_NoFiles"), Session.Name, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (FilesVisible)
        {
            _filesWidth = _filesCol.ActualWidth;
            _files!.Visibility = Visibility.Collapsed;
            _splitter.Visibility = Visibility.Collapsed;
            _splitCol.Width = new GridLength(0);
            _filesCol.MinWidth = 0;
            _filesCol.Width = new GridLength(0);
            Focus();
            return;
        }

        if (_files == null)
        {
            _files = new SftpPanel(this);
            SetColumn(_files, 2);
            Children.Add(_files);
        }
        _files.Visibility = Visibility.Visible;
        _splitter.Visibility = Visibility.Visible;
        _splitCol.Width = new GridLength(5);
        _filesCol.MinWidth = 260;
        _filesCol.Width = new GridLength(Math.Max(260, _filesWidth));
        _files.Activate();
    }

    /// <summary>
    /// Opens a separate SFTP session to this tab's server, over the same jump hosts, with the
    /// credentials the terminal used (2FA codes are asked again). Blocking – call from a background thread.
    /// </summary>
    public (SftpClient Client, SshRoute Route) ConnectSftp()
    {
        var c = _creds ?? throw new InvalidOperationException("not logged in");
        var route = new SshRoute
        {
            VerifyHostKey = HostKeyVerifier.Verify,
            AskPrompt = (hop, prompt, echo) => Dispatcher.Invoke(() => PromptDialog.Ask(Owner, hop, prompt, secret: !echo)?.Value)
        };
        route.Jumps.AddRange(c.Jumps);
        route.KeepAlive = KeepAliveOf(Session);
        try
        {
            var sftp = route.Connect(Session, c.User, c.Password, c.Key,
                info => new SftpClient(info));
            return (sftp, route);
        }
        catch
        {
            route.Dispose();
            throw;
        }
    }

    // ---------- output to the terminal page ----------

    void OnOutput(string text)
    {
        LogOutput(text);
        lock (_pending)
        {
            _pending.Append(text);
            if (_flushScheduled) return;
            _flushScheduled = true;
        }
        Dispatcher.BeginInvoke(FlushOutput, System.Windows.Threading.DispatcherPriority.Background);
    }

    void FlushOutput()
    {
        string s;
        lock (_pending)
        {
            s = _pending.ToString();
            _pending.Clear();
            _flushScheduled = false;
        }
        if (s.Length > 0) WriteLocal(s);
    }

    void WriteLocal(string text) => PostJson(new { t = "out", d = text });

    void PostJson(object o)
    {
        if (_disposed || _web.CoreWebView2 == null) return;
        try { _web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(o)); }
        catch { /* webview closing */ }
    }

    // ---------- public API used by the main window ----------

    /// <summary>Types text into the shell (used by the command panel). Does not press Enter.</summary>
    public void SendText(string text)
    {
        if (State != TabState.Connected) return;
        var t = NormalizeNewlines(text);
        _conn?.Send(t);
        UserInput?.Invoke(this, t);
        Focus();
    }

    /// <summary>A pinned command already expanded for this tab. Not mirrored: the caller sends to each tab itself.</summary>
    public void SendCommand(string text)
    {
        if (State == TabState.Connected) _conn?.Send(NormalizeNewlines(text));
    }

    /// <summary>Broadcast: text typed in another tab. Does not raise UserInput again (no loops).</summary>
    public void SendMirrored(string text)
    {
        if (State == TabState.Connected) _conn?.Send(text);
    }

    public void SetFontSize(int size)
    {
        PostJson(new { t = "font", size });
        _pane?.SetFontSize(size);
    }

    // ---------- split view: a second terminal in the same tab ----------

    readonly Grid _area = new();
    TerminalView? _pane;
    DockPanel? _paneWrap;
    GridSplitter? _paneSplitter;
    Border? _titleMain, _titlePane;
    TerminalView _focusedPane;
    // Frozen: static brushes may be created on any thread (e.g. the SSH output thread) and must be usable on the UI thread.
    static readonly System.Windows.Media.Brush ActiveTitle = Frozen(System.Windows.Media.Color.FromArgb(0x66, 0x3B, 0x8E, 0xEA));

    static System.Windows.Media.Brush Frozen(System.Windows.Media.Color c)
    {
        var b = new System.Windows.Media.SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>True for the second terminal of a split tab (it cannot be split again).</summary>
    public bool IsPane { get; init; }

    public TerminalView? Pane => _pane;

    /// <summary>The terminal of this tab that has (last had) the focus: this one or the split pane.</summary>
    public TerminalView FocusedPane => _pane != null ? _focusedPane : this;

    /// <summary>The terminal page got the keyboard focus.</summary>
    public event Action? Focused;

    /// <summary>The focus moved between the two halves of a split tab.</summary>
    public event Action? FocusedPaneChanged;

    /// <summary>A split pane was created: the main window wires its events (shortcuts).</summary>
    public event Action<TerminalView>? PaneCreated;

    public void Split(SessionEntry session, bool vertical)
    {
        if (IsPane || _pane != null || _disposed) return;
        var pane = new TerminalView(session) { IsPane = true };
        _pane = pane;
        _titleMain = MakeTitle(Session.Name, null);
        _titlePane = MakeTitle(session.Name, () => CloseSplit(ask: true));
        _paneWrap = new DockPanel();
        DockPanel.SetDock(_titlePane, Dock.Top);
        _paneWrap.Children.Add(_titlePane);
        _paneWrap.Children.Add(pane);
        _paneSplitter = new GridSplitter
        {
            Background = System.Windows.Media.Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext
        };

        _area.RowDefinitions.Clear();
        _area.ColumnDefinitions.Clear();
        if (!vertical)
        {
            // [title | web] | splitter | [pane]
            _area.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _area.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _area.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 150 });
            _area.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            _area.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 150 });
            Place(_titleMain, 0, 0);
            Place(_web, 1, 0);
            Place(_paneSplitter, 0, 1, rowSpan: 2);
            Place(_paneWrap, 0, 2, rowSpan: 2);
            _paneSplitter.ResizeDirection = GridResizeDirection.Columns;
        }
        else
        {
            // title / web / splitter / [pane]
            _area.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _area.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 80 });
            _area.RowDefinitions.Add(new RowDefinition { Height = new GridLength(5) });
            _area.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 80 });
            Place(_titleMain, 0, 0);
            Place(_web, 1, 0);
            Place(_paneSplitter, 2, 0);
            Place(_paneWrap, 3, 0);
            _paneSplitter.ResizeDirection = GridResizeDirection.Rows;
        }
        _area.Children.Add(_titleMain);
        _area.Children.Add(_paneSplitter);
        _area.Children.Add(_paneWrap);

        pane.Focused += () => SetFocusedPane(pane);
        PaneCreated?.Invoke(pane);
        SetFocusedPane(pane);
        _ = InitPaneAsync(pane);
    }

    async Task InitPaneAsync(TerminalView pane)
    {
        try { await pane.InitAsync(); }
        catch (Exception ex)
        {
            CloseSplit(ask: false);
            MessageBox.Show(Owner ?? Application.Current.MainWindow!, Loc.T("Err_WebView2") + "\n\n" + ex.Message, AppInfo.Name);
        }
    }

    void Place(UIElement el, int row, int col, int rowSpan = 1)
    {
        Grid.SetRow(el, row);
        Grid.SetColumn(el, col);
        Grid.SetRowSpan(el, rowSpan);
    }

    static Border MakeTitle(string text, Action? onClose)
    {
        var dp = new DockPanel();
        if (onClose != null)
        {
            var x = new Button
            {
                Content = "✕", FontSize = 10, Padding = new Thickness(4, 0, 4, 0), Margin = new Thickness(6, 0, 0, 0),
                Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0),
                ToolTip = Loc.T("Split_Close")
            };
            x.Click += (_, _) => onClose();
            DockPanel.SetDock(x, Dock.Right);
            dp.Children.Add(x);
        }
        dp.Children.Add(new TextBlock { Text = text, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
        return new Border { Child = dp, Padding = new Thickness(6, 1, 2, 1), CornerRadius = new CornerRadius(3) };
    }

    void SetFocusedPane(TerminalView v)
    {
        if (_pane == null) { _focusedPane = this; return; }
        bool changed = !ReferenceEquals(_focusedPane, v);
        _focusedPane = v;
        if (_titleMain != null) _titleMain.Background = ReferenceEquals(v, this) ? ActiveTitle : System.Windows.Media.Brushes.Transparent;
        if (_titlePane != null) _titlePane.Background = ReferenceEquals(v, _pane) ? ActiveTitle : System.Windows.Media.Brushes.Transparent;
        if (changed) FocusedPaneChanged?.Invoke();
    }

    /// <summary>Closes the second terminal of the tab.</summary>
    public void CloseSplit(bool ask)
    {
        var p = _pane;
        if (p == null) return;
        if (ask && p.State == TabState.Connected &&
            MessageBox.Show(Owner ?? Application.Current.MainWindow!, Loc.T("Confirm_CloseTab", p.Session.Name), AppInfo.Name,
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes)
            return;
        _pane = null;
        _area.Children.Remove(_paneWrap);
        _area.Children.Remove(_paneSplitter);
        _area.Children.Remove(_titleMain);
        p.Dispose();
        _paneWrap = null; _paneSplitter = null; _titleMain = null; _titlePane = null;
        _area.RowDefinitions.Clear();
        _area.ColumnDefinitions.Clear();
        Place(_web, 0, 0);
        _focusedPane = this;
        FocusedPaneChanged?.Invoke();
        Focus();
    }

    public new void Focus()
    {
        _web.Focus();
        PostJson(new { t = "focus" });
    }

    public void Reconnect()
    {
        CancelAutoReconnect();
        _autoAttempt = 0;
        if (State == TabState.Disconnected) _ = ConnectAsync();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CancelAutoReconnect();
        StopLog();
        Theme.Changed -= OnThemeChanged;
        _files?.Dispose();
        _pane?.Dispose();
        _creds = null;
        _conn?.Dispose();
        _conn = null;
        try { _web.Dispose(); } catch { }
    }
}
