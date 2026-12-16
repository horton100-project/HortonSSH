using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using HortonSSH.Models;
using HortonSSH.Services;
using HortonSSH.Views;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace HortonSSH.Terminal;

public enum TabState { Connecting, Connected, Disconnected }

/// <summary>
/// The content of one tab: the xterm.js page in the system web view (WebView2 on Windows,
/// WebKit on macOS, WebKitGTK on Linux), wired to an SSH shell or a serial port.
/// Page → host: invokeCSharpAction(json). Host → page: hostMsg(obj).
/// </summary>
public sealed partial class TerminalView : Grid, IDisposable
{
    public SessionEntry Session { get; }
    public TabState State { get; private set; } = TabState.Connecting;
    public event Action? StateChanged;
    /// <summary>The VNC page's "full screen" button: only this tab should fill the screen (MainWindow does it).</summary>
    public event Action? FullscreenRequested;
    void RequestFullscreen() => FullscreenRequested?.Invoke();
    /// <summary>MainWindow tells the page whether the tab is full screen (button state).</summary>
    public void SetFullscreenState(bool on) => Post(new { t = "fullscreen", on });

    /// <summary>Text the user sent to this tab (keys, paste). Used to mirror it in broadcast mode.</summary>
    public event Action<TerminalView, string>? UserInput;

    /// <summary>An app shortcut pressed in the terminal (nexttab, close, quick, ...).</summary>
    public event Action<string>? Shortcut;

    /// <summary>Ctrl+Shift+B pressed in the terminal.</summary>
    public event Action? BroadcastToggleRequested;

    /// <summary>Takes part in broadcast typing (the checkbox on the tab).</summary>
    public bool InBroadcast { get; set; }

    readonly NativeWebView _web = new();
    ITerminalConnection? _conn;
    bool _loaded, _ready, _disposed, _pageShown;
    readonly HashSet<Guid> _forcePasswordPrompt = new(); // sessions whose saved password failed
    uint _cols = 120, _rows = 30;

    // Output batching: SSH data arrives on a background thread in many small pieces.
    readonly StringBuilder _pending = new();
    bool _flushScheduled;

    // Credentials of the last successful login (auto reconnect, file panel). Memory only, while the tab is open.
    (List<JumpHop> Jumps, string User, string? Password, PrivateKeyFile? Key)? _creds;

    // File panel on the right side of the tab
    SftpPanel? _files;
    readonly ColumnDefinition _splitCol = new(0, GridUnitType.Pixel);
    readonly ColumnDefinition _filesCol = new(0, GridUnitType.Pixel);
    readonly GridSplitter _splitter = new() { Background = Brushes.Transparent, IsVisible = false, ResizeDirection = GridResizeDirection.Columns };
    double _filesWidth = 480;

    // AI assistant panel, right of the file panel
    AiPanel? _ai;
    readonly ColumnDefinition _aiSplitCol = new(0, GridUnitType.Pixel);
    readonly ColumnDefinition _aiCol = new(0, GridUnitType.Pixel);
    readonly GridSplitter _aiSplitter = new() { Background = Brushes.Transparent, IsVisible = false, ResizeDirection = GridResizeDirection.Columns };
    double _aiWidth = 420;
    TaskCompletionSource<string>? _selWait;
    string? _remoteSystem;
    bool _remoteSystemAsked;

    public TerminalView(SessionEntry session)
    {
        Session = session;
        ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 200 });
        ColumnDefinitions.Add(_splitCol);
        ColumnDefinitions.Add(_filesCol);
        ColumnDefinitions.Add(_aiSplitCol);
        ColumnDefinitions.Add(_aiCol);
        SetColumn(_aiSplitter, 3);
        Children.Add(_aiSplitter);
        _area.Children.Add(_web);       // the terminal (and the split pane, if any) live in _area
        Children.Add(_area);
        SetColumn(_splitter, 1);
        Children.Add(_splitter);
        _focusedPane = this;
        Focused += () => SetFocusedPane(this);

        _web.AdapterCreated += (_, _) =>
        {
            if (_loaded) return;
            _pageShown = false;
            _loaded = true;
            if (Session.IsVnc) LoadVncPage(); // the VNC page, served by this tab's bridge
            else _web.NavigateToString(App.TerminalHtml);
        };
        // Only our own page may ever be shown: once it is loaded, every further navigation (a dropped
        // link or file, a script) is refused, so no other page can reach the page -> host bridge.
        _web.NavigationStarted += (_, e) =>
        {
            if (Session.IsVnc) VncLog.Write($"navigation started (page shown before: {_pageShown}) {e.Request}");
            if (_pageShown) e.Cancel = true;
        };
        _web.NavigationCompleted += async (_, e) =>
        {
            if (Session.IsVnc) VncLog.Write($"navigation completed {e.Request} ok={e.IsSuccess}");
            _pageShown = true;
            // In case the first "ready" was sent before the bridge existed.
            await Js("window.__avalonia = true; if (window.hostReady) window.hostReady();");
        };
        _web.WebMessageReceived += (_, e) => OnWebMessage(e.Body);
        AppTheme.Changed += OnThemeChanged;
    }

    void OnThemeChanged() => ApplyAppearance(); // the "auto" scheme follows light/dark mode

    /// <summary>Sends font, colors and cursor from the settings to the terminal page.</summary>
    public void ApplyAppearance()
    {
        var st = AppData.Settings;
        var sch = TerminalSchemes.Effective();
        var (r, g, b) = TerminalSchemes.Rgb(sch.Background);
        Background = new ImmutableSolidColorBrush(Color.FromRgb((byte)r, (byte)g, (byte)b));
        Post(new { t = "theme", dark = sch.Dark, theme = sch.Colors });
        Post(new { t = "font", size = st.FontSize, family = st.TerminalFont });
        Post(new { t = "cursor", style = st.CursorStyle, blink = st.CursorBlink });
        _pane?.ApplyAppearance();
    }

    Window? Owner => TopLevel.GetTopLevel(this) as Window ?? Dialogs.MainWindow;

    // ---------- messages from the terminal page ----------

    void OnWebMessage(string? body)
    {
        if (string.IsNullOrEmpty(body)) return;
        JsonElement m;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.String) // sent as a JSON string
            {
                using var inner = JsonDocument.Parse(root.GetString() ?? "{}");
                m = inner.RootElement.Clone();
            }
            else m = root.Clone();
        }
        catch { return; }

        if (Session.IsVnc)
        {
            var vt = Str(m, "t");
            if (vt != "chunk") VncLog.Write("page -> host: " + vt + (vt is "disconnected" or "secfail" or "log" ? " " + body : ""));
            OnVncMessage(vt, m);
            return;
        }

        switch (Str(m, "t"))
        {
            case "ready":
                ReadSize(m);
                if (_ready)
                {
                    // The page was loaded again (asked after load, or reloaded): settings and size again.
                    ApplyAppearance();
                    Post(new { t = "labels", search = Loc.T("Term_SearchPh") });
                    ApplyKeymap();
                    _conn?.Resize(_cols, _rows);
                    break;
                }
                _ready = true;
                ApplyAppearance();
                Post(new { t = "labels", search = Loc.T("Term_SearchPh") });
                ApplyKeymap();
                _ = ConnectAsync();
                break;

            case "in":
                var d = Str(m, "d");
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
                ReadSize(m);
                _conn?.Resize(_cols, _rows);
                break;

            case "copy":
                var c = Str(m, "d");
                if (c.Length > 0) _ = SetClipboardAsync(c);
                break;

            case "paste":
                _ = PasteAsync();
                break;

            case "sel":
                _selWait?.TrySetResult(Str(m, "d"));
                break;

            case "link":
                _ = OpenLinkAsync(Str(m, "u"));
                break;

            case "focused":
                Focused?.Invoke();
                break;

            case "key":
                Shortcut?.Invoke(Str(m, "k"));
                break;

            case "bcast":
                BroadcastToggleRequested?.Invoke();
                break;
        }
    }

    static string Str(JsonElement m, string name) =>
        m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    void ReadSize(JsonElement m)
    {
        if (m.TryGetProperty("cols", out var c) && c.TryGetUInt32(out var cols) && cols > 0) _cols = cols;
        if (m.TryGetProperty("rows", out var r) && r.TryGetUInt32(out var rows) && rows > 0) _rows = rows;
    }

    async Task SetClipboardAsync(string text)
    {
        var cb = TopLevel.GetTopLevel(this)?.Clipboard;
        if (cb == null) return;
        try { await cb.SetTextAsync(text); } catch { }
    }

    async Task PasteAsync()
    {
        if (State != TabState.Connected) return;
        var cb = TopLevel.GetTopLevel(this)?.Clipboard;
        if (cb == null) return;
        string? text = null;
        try { text = await cb.TryGetTextAsync(); } catch { }
        if (string.IsNullOrEmpty(text) || State != TabState.Connected) return;

        // Hidden control characters (ESC…) could end the bracketed paste early and run the rest:
        // removed, and the user is told.
        text = StripControl(text, out bool stripped);
        bool oneLine = text.IndexOfAny(new[] { '\r', '\n' }) < 0;
        if (stripped && oneLine) // several lines: said in the question below
        {
            if (!await Dialogs.Confirm(Loc.T("Paste_Title"), Loc.T("Paste_Stripped", Preview(text)), warning: true, owner: Owner)) return;
            if (State != TabState.Connected || text.Length == 0) return;
        }

        // Several lines run right away in most shells (and hidden line breaks in text copied from a web
        // page are a known trick): ask first, and say so when broadcast sends them to other tabs too.
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        // Not asked when switched off (Tools menu, or for this connection with the tick box below); always
        // asked when it goes to several tabs (broadcast) or hidden control characters were removed.
        bool quiet = !InBroadcast && !stripped && (!AppData.Settings.PasteWarnMultiLine || Session.NoPasteWarning);
        if (lines.Length > 1 && !quiet)
        {
            var shown = lines.Where(l => l.Length > 0).Take(8)
                .Select(l => l.Length > 100 ? l[..100] + "…" : l);
            var preview = string.Join("\n", shown) + (lines.Length > 9 ? "\n…" : "");
            var key = InBroadcast ? "Paste_ConfirmBc" : "Paste_Confirm";
            var q = (stripped ? Loc.T("Paste_StrippedNote") + "\n\n" : "") + Loc.T(key, lines.Length, preview);
            if (InBroadcast || stripped)
            {
                if (!await Dialogs.Confirm(Loc.T("Paste_Title"), q, warning: true, owner: Owner)) return;
            }
            else
            {
                var (yes, dontAsk) = await Dialogs.ConfirmCheck(Loc.T("Paste_Title"), q, Loc.T("Paste_DontAsk", Session.Name),
                                                                warning: true, owner: Owner);
                if (!yes) return;
                if (dontAsk) SaveSecret(Session, x => x.NoPasteWarning = true);
            }
            if (State != TabState.Connected) return;
        }
        // The page pastes it (bracketed paste); what it sends comes back as input ("in"), mirrored to
        // the broadcast tabs from there.
        Post(new { t = "paste", d = text });
    }

    static string NormalizeNewlines(string s) => s.Replace("\r\n", "\r").Replace('\n', '\r');

    /// <summary>
    /// Removes terminal control characters (ESC, other C0 and C1 codes; tab and line breaks stay) from text
    /// that is about to be pasted or typed in. "\x1b[201~" inside a paste would end the bracketed paste and
    /// let the rest run as if typed.
    /// </summary>
    public static string StripControl(string text, out bool removed)
    {
        var sb = new StringBuilder(text.Length);
        removed = false;
        foreach (var c in text)
        {
            if (c is '\t' or '\n' or '\r' || !(c < 0x20 || c == 0x7F || c is >= '\u0080' and <= '\u009F')) sb.Append(c);
            else removed = true;
        }
        return removed ? sb.ToString() : text;
    }

    static string Preview(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        return string.Join("\n", lines.Take(8).Select(l => l.Length > 100 ? l[..100] + "…" : l)) + (lines.Length > 8 ? "\n…" : "");
    }

    /// <summary>A link clicked in the terminal (OSC 8 from the server): only http / https, after asking.</summary>
    async Task OpenLinkAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp))
            return;
        var shown = u.AbsoluteUri.Length > 300 ? u.AbsoluteUri[..300] + "…" : u.AbsoluteUri;
        if (!await Dialogs.Confirm(Loc.T("Link_Title"), Loc.T("Link_Open", shown, u.Host), warning: true, owner: Owner)) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }); } catch { }
    }

    // ---------- connect ----------

    /// <param name="reuseCreds">Auto-reconnect: use the credentials of the last successful login, no dialogs.</param>
    async Task ConnectAsync(bool reuseCreds = false)
    {
        if (_disposed || !_ready || State == TabState.Connected || (State == TabState.Connecting && _conn != null)) return;
        SetState(TabState.Connecting);

        if (Session.IsSerial) { await ConnectSerialAsync(); return; }
        if (Session.IsVnc) { await ConnectVncAsync(); return; }
        if (await TryConnectSharedAsync()) return;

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
            var chain = BuildJumpChain(Session, out var chainError);
            if (chain == null) { Disconnected(chainError); return; }

            // Collect credentials up front (dialogs), outermost jump host first.
            jumps = new List<JumpHop>();
            foreach (var js in chain)
            {
                var c = await PrepareHop(js);
                if (c == null) { Disconnected(Loc.T("Conn_Cancelled")); return; }
                jumps.Add(new JumpHop(js, c.Value.User, c.Value.Password, c.Value.Key));
            }
            var target = await PrepareHop(Session);
            if (target == null) { Disconnected(Loc.T("Conn_Cancelled")); return; }
            (user, password, key) = target.Value;
        }
        if (_disposed) return;

        var via = jumps.Count > 0 ? " " + Loc.T("Conn_Via", string.Join(" → ", jumps.Select(j => j.Session.Name))) : "";
        WriteLocal($"\x1b[90m{Loc.T("Conn_Connecting", $"{user}@{Session.Host}:{Session.Port}{via}")}\x1b[0m\r\n");

        var conn = new SshConnection(Session, user)
        {
            VerifyHostKey = HostKeyVerifier.Verify,
            AskPrompt = (hop, prompt, echo) => Dialogs.OnUi(() => Dialogs.Prompt(hop, prompt, secret: !echo, owner: Owner)),
            AskPassword = AskPasswordLater
        };
        conn.Jumps.AddRange(jumps);
        conn.KeepAlive = KeepAliveOf(Session);
        conn.Output += OnOutput;
        // err == null: normal logout (exit) – no automatic reconnect then.
        conn.Closed += err => Dispatcher.UIThread.Post(() => { if (ReferenceEquals(_conn, conn)) Disconnected(err, retry: err != null); });

        _conn?.Dispose();
        _conn = conn;

        try
        {
            uint cols = _cols, rows = _rows;
            await Task.Run(() => conn.Connect(password, key, cols, rows));
            if (_disposed) { conn.Dispose(); return; }
            _forcePasswordPrompt.Clear();
            // Passwords asked during the login (after the agent keys) are kept for reconnect and SFTP.
            if (conn.AskedPasswords.Count > 0)
            {
                jumps = jumps.Select(j => j.Password == null && conn.AskedPasswords.TryGetValue(j.Session.Id, out var p) ? j with { Password = p } : j).ToList();
                if (password == null && conn.AskedPasswords.TryGetValue(Session.Id, out var tp)) password = tp;
            }
            _creds = (jumps, user, password, key);
            SetState(TabState.Connected);
            conn.Resize(_cols, _rows); // in case the tab was resized while connecting
            StartTunnels(conn);
            _autoAttempt = 0;
            if (Session.LogToFile && !IsLogging) StartLog();
            else if (IsLogging) LogLine(Loc.T("Log_Reconnected", DateTime.Now));
            _ = SendStartupCommandAsync(conn);
            FocusTerminal();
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
            var hop = conn.CurrentHop ?? Session;
            // No common algorithm: maybe an old device that only knows the weak ones we no longer offer.
            var hint = !hop.LegacyAlgorithms && (ex.Message.Contains("not supported", StringComparison.OrdinalIgnoreCase)
                        || ex.Message.Contains("no matching", StringComparison.OrdinalIgnoreCase))
                ? " " + Loc.T("Conn_TryLegacy") : "";
            Disconnected(HopPrefix(hop) + ex.Message + hint, retry: _autoAttempt > 0);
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
        sc.Closed += err => Dispatcher.UIThread.Post(() => { if (ReferenceEquals(_conn, sc)) Disconnected(err, retry: err != null); });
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
            FocusTerminal();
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
            WriteLocal("\x1b[90m[BREAK]\x1b[0m");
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

        var results = conn.StartTunnels(list, (t, msg) => Dispatcher.UIThread.Post(() =>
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
    /// <summary>The jump hosts in front of a session (outermost first). Null + error when one is missing or loops.</summary>
    List<SessionEntry>? BuildJumpChain(SessionEntry start, out string? error)
    {
        error = null;
        var chain = new List<SessionEntry>();
        var seen = new HashSet<Guid> { start.Id };
        var cur = start;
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
    async Task<(string User, string? Password, PrivateKeyFile? Key)?> PrepareHop(SessionEntry s)
    {
        var user = s.User;
        if (string.IsNullOrWhiteSpace(user))
        {
            var r = await Dialogs.Prompt(s.Name, Loc.T("Conn_LoginAs"), initial: Environment.UserName.ToLowerInvariant(), owner: Owner);
            if (r == null) return null;
            user = r.Trim();
        }

        if (s.Auth == AuthKind.Password)
        {
            var password = _forcePasswordPrompt.Contains(s.Id) ? null : Secrets.Unprotect(s.ProtectedPassword);
            // Automatic keys (SSH agent, ~/.ssh/id_*): try them first, the password is asked only if the server still wants it.
            if (password == null && s.UseAgent && AppData.Settings.AutoKeys && await Task.Run(() => SshAgent.AutoKeys().Count > 0))
                return (user, null, null);
            if (password == null)
            {
                var r = await Dialogs.PromptEx(s.Name, Loc.T("Conn_PasswordFor", $"{user}@{s.Host}"),
                    secret: true, rememberLabel: Secrets.CanSave ? Loc.T("Conn_RememberPassword", Secrets.StoreName) : null, owner: Owner);
                if (r == null) return null;
                password = r.Value.Value;
                if (r.Value.Remember) SaveSecret(s, x => x.ProtectedPassword = Secrets.Protect(password));
            }
            return (user, password, null);
        }

        var key = await LoadKey(s);
        return key == null ? null : (user, null, key);
    }

    /// <summary>
    /// Loads the session's private key. Self-repairing: a missing, wrong or broken key file is
    /// reported and another file can be chosen (remembered for the session); the passphrase is asked
    /// again when wrong. The key file itself is never changed or deleted.
    /// </summary>
    async Task<PrivateKeyFile?> LoadKey(SessionEntry session)
    {
        var path = KeyFiles.Normalize(session.KeyPath ?? "");
        for (int tries = 0; tries < 5; tries++)
        {
            var (kind, error) = KeyFiles.Check(path);
            if (kind is KeyFiles.Kind.Missing or KeyFiles.Kind.Invalid)
            {
                var msg = kind == KeyFiles.Kind.Missing
                    ? Loc.T("Conn_KeyNotFound", path)
                    : Loc.T("Key_Invalid", path, error ?? "");
                WriteLocal($"\x1b[31m{(kind == KeyFiles.Kind.Missing ? msg : Loc.T("Conn_KeyError") + " " + error)}\x1b[0m\r\n");
                if (kind == KeyFiles.Kind.Invalid && !await Dialogs.Confirm(Loc.T("Key_Title"), msg, owner: Owner)) return null;
                var chosen = await Dialogs.PickFile(Loc.T("Key_Title"), Owner);
                if (chosen == null) return null;
                path = KeyFiles.Normalize(chosen);
                var keep = path;
                SaveSecret(session, x => x.KeyPath = keep); // remembered for next time
                continue;
            }
            if (kind == KeyFiles.Kind.Ok) return new PrivateKeyFile(path);

            // Encrypted key: the saved passphrase first, then ask (again while it is wrong).
            if (Secrets.Unprotect(session.ProtectedKeyPassphrase) is { } saved && KeyFiles.TryOpen(path, saved) is { } k0)
                return k0;
            string prompt = Loc.T("Conn_KeyPassphrase", Path.GetFileName(path));
            for (int p = 0; p < 3; p++)
            {
                var r = await Dialogs.PromptEx(session.Name, prompt, secret: true,
                    rememberLabel: Secrets.CanSave ? Loc.T("Conn_RememberPassword", Secrets.StoreName) : null, owner: Owner);
                if (r == null) return null;
                if (KeyFiles.TryOpen(path, r.Value.Value) is { } k)
                {
                    if (r.Value.Remember) SaveSecret(session, x => x.ProtectedKeyPassphrase = Secrets.Protect(r.Value.Value));
                    return k;
                }
                prompt = Loc.T("Key_WrongPassphrase") + "\n\n" + Loc.T("Conn_KeyPassphrase", Path.GetFileName(path));
            }
            WriteLocal($"\x1b[31m{Loc.T("Key_WrongPassphrase")}\x1b[0m\r\n");
            return null;
        }
        return null;
    }

    /// <summary>Updates a session and its saved copy (found by Id) and writes sessions.json.</summary>
    /// <summary>SshRoute.AskPassword: the password question, from the login's background thread.</summary>
    string? AskPasswordLater(SessionEntry hop, string user) => Dialogs.OnUi(async () =>
    {
        var r = await Dialogs.PromptEx(hop.Name, Loc.T("Conn_PasswordFor", $"{user}@{hop.Host}"),
            secret: true, rememberLabel: Secrets.CanSave ? Loc.T("Conn_RememberPassword", Secrets.StoreName) : null, owner: Owner);
        if (r == null) return null;
        var pw = r.Value.Value;
        if (r.Value.Remember) SaveSecret(hop, x => x.ProtectedPassword = Secrets.Protect(pw));
        return (string?)pw;
    });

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

        if (Session.IsVnc)
        {
            VncDropTunnel();
            // The VNC page shows one message (with a "reconnect" button)
            if (retry && Session.AutoReconnect && _vncWasConnected && _autoAttempt < MaxAutoAttempts)
            {
                var wait = Math.Min(60, 5 << Math.Min(_autoAttempt, 4));
                WriteLocal(msg + "\n\n" + Loc.T("Vnc_AutoWaiting", wait, _autoAttempt + 1, MaxAutoAttempts));
                _ = AutoReconnectAsync(wait);
                return;
            }
            bool vncGaveUp = retry && Session.AutoReconnect && _vncWasConnected && _autoAttempt >= MaxAutoAttempts;
            _autoAttempt = 0;
            WriteLocal(vncGaveUp ? msg + "\n\n" + Loc.T("Auto_GaveUp") : msg);
            return;
        }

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
            Storage.PrivateDir(LogFolder); // a log holds everything the terminal showed
            var bad = Path.GetInvalidFileNameChars();
            var safe = string.Concat(Session.Name.Select(c => bad.Contains(c) ? '_' : c));
            var path = Path.Combine(LogFolder, $"{safe}_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.log");
            var w = new StreamWriter(Storage.CreatePrivate(path, FileMode.Append), new UTF8Encoding(true)) { AutoFlush = true };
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
        Post(new { t = "search" });
    }

    void SetState(TabState s)
    {
        State = s;
        StateChanged?.Invoke();
        if (s == TabState.Connected && FilesVisible) _files!.Activate();
        if (s == TabState.Connected && !Session.IsVnc)
        {
            // The terminal could stay sized / scrolled for a moment before the login (only a tab switch fixed
            // it): fit again and go to the bottom, now and a bit later (banner and prompt still arriving).
            Post(new { t = "refit" });
            DispatcherTimer.RunOnce(() => Post(new { t = "refit" }), TimeSpan.FromMilliseconds(400));
            DispatcherTimer.RunOnce(() => Post(new { t = "refit" }), TimeSpan.FromMilliseconds(1500));
        }
    }

    // ---------- file panel (SFTP) ----------

    public bool FilesVisible => _files?.IsVisible == true;

    /// <summary>
    /// True once the terminal has logged in (the file panel reuses those credentials); a VNC tab without
    /// an SSH connection uses the VNC server's own file transfer (it asks for the password if needed).
    /// </summary>
    public bool CanOpenFiles => !_disposed && (_creds != null || VncFilesDirect);

    /// <summary>The file panel's connection: SFTP, or for a VNC tab without SSH the VNC server's file transfer. Blocking.</summary>
    public IRemoteFs ConnectFiles()
    {
        if (VncFilesDirect) return VncFiles.Connect(Session.Host.Trim(), Session.Port, VncFtPassword);
        var (client, route) = ConnectSftp();
        return new SftpFs(client, route);
    }

    public void ToggleFiles()
    {
        if (Session.IsSerial)
        {
            _ = Dialogs.Message(Session.Name, Loc.T("Serial_NoFiles"), Owner);
            return;
        }
        if (Session.IsVnc && !FilesVisible)
        {
            // With an SSH connection set, the files come over it (log in to that first, asks if needed);
            // without one, over the VNC server's own file transfer (TightVNC 2.x).
            if (SshTarget != null && _creds == null) { _ = OpenVncFilesAsync(); return; }
        }
        if (FilesVisible)
        {
            _filesWidth = _filesCol.ActualWidth;
            FilesToggled?.Invoke(false, _filesCol.ActualWidth + _splitCol.ActualWidth);
            _files!.IsVisible = false;
            _splitter.IsVisible = false;
            _splitCol.Width = new GridLength(0);
            _filesCol.MinWidth = 0;
            _filesCol.Width = new GridLength(0);
            FocusTerminal();
            return;
        }

        if (_files == null)
        {
            _files = new SftpPanel(this);
            SetColumn(_files, 2);
            Children.Add(_files);
        }
        FilesToggled?.Invoke(true, Math.Max(260, _filesWidth) + 5);
        _files.IsVisible = true;
        _splitter.IsVisible = true;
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
        var owner = Dialogs.MainWindow;
        var route = new SshRoute
        {
            VerifyHostKey = HostKeyVerifier.Verify,
            AskPrompt = (hop, prompt, echo) => Dialogs.OnUi(() => Dialogs.Prompt(hop, prompt, secret: !echo, owner: owner)),
            AskPassword = AskPasswordLater
        };
        route.Jumps.AddRange(c.Jumps);
        var target = SshTarget ?? Session; // a VNC tab: its SSH session
        route.KeepAlive = KeepAliveOf(target);
        try
        {
            var sftp = route.Connect(target, c.User, c.Password, c.Key, info => new SftpClient(info));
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
        Dispatcher.UIThread.Post(FlushOutput, DispatcherPriority.Background);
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

    void WriteLocal(string text) => Post(new { t = "out", d = text });

    // Scripts are queued so the page gets the messages in order, one at a time.
    readonly Queue<string> _scripts = new();
    bool _sending;

    void Post(object o)
    {
        if (_disposed || !_ready) return; // before "ready" the page cannot take messages
        _scripts.Enqueue("window.hostMsg && window.hostMsg(" + JsonSerializer.Serialize(o) + ")");
        if (!_sending) _ = PumpAsync();
    }

    async Task PumpAsync()
    {
        _sending = true;
        try
        {
            while (_scripts.Count > 0 && !_disposed)
                await Js(_scripts.Dequeue());
        }
        finally { _sending = false; }
    }

    async Task Js(string script)
    {
        if (_disposed) return;
        try { await _web.InvokeScript(script); } catch { /* page not ready / closing */ }
    }

    // ---------- public API used by the main window ----------

    /// <summary>Types text into the shell (used by the command panel). Does not press Enter.</summary>
    public void SendText(string text)
    {
        if (State != TabState.Connected) return;
        var t = NormalizeNewlines(text);
        _conn?.Send(t);
        UserInput?.Invoke(this, t);
        FocusTerminal();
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
        Post(new { t = "font", size });
        _pane?.SetFontSize(size);
    }

    // ---------- split view: a second terminal in the same tab ----------

    readonly Grid _area = new();
    TerminalView? _pane;
    DockPanel? _paneWrap;
    GridSplitter? _paneSplitter;
    Border? _titleMain, _titlePane;
    TerminalView _focusedPane;
    static readonly IBrush ActiveTitle = new ImmutableSolidColorBrush(Color.FromArgb(0x66, 0x3B, 0x8E, 0xEA));

    /// <summary>True for the second terminal of a split tab (it cannot be split again).</summary>
    public bool IsPane { get; init; }

    /// <summary>Split of the same server: open the shell on this view's connection (no new login).</summary>
    public TerminalView? ShareFrom { get; init; }

    /// <summary>
    /// A pane of the same server: a second shell on the main view's logged-in connection – opens at once,
    /// no password or 2FA again. False (normal login follows) when that connection is not up.
    /// </summary>
    async Task<bool> TryConnectSharedAsync()
    {
        if (ShareFrom?._conn is not SshConnection parent || !parent.IsConnected) return false;
        var conn = SshConnection.ShareOf(parent);
        conn.Output += OnOutput;
        conn.Closed += err => Dispatcher.UIThread.Post(() => { if (ReferenceEquals(_conn, conn)) Disconnected(err, retry: err != null); });
        _conn?.Dispose();
        _conn = conn;
        try
        {
            uint cols = _cols, rows = _rows;
            await Task.Run(() => conn.ConnectShared(cols, rows));
            if (_disposed) { conn.Dispose(); return true; }
            SetState(TabState.Connected);
            conn.Resize(_cols, _rows);
            WriteLocal($"\x1b[90m{Loc.T("Split_Shared")}\x1b[0m\r\n");
            _autoAttempt = 0;
            _ = SendStartupCommandAsync(conn);
            FocusTerminal();
            return true;
        }
        catch
        {
            conn.Dispose();
            _conn = null;
            return false; // a new login instead
        }
    }

    public TerminalView? Pane => _pane;

    /// <summary>The terminal of this tab that has (last had) the focus: this one or the split pane.</summary>
    public TerminalView FocusedPane => _pane != null ? _focusedPane : this;

    /// <summary>The tab is split into two terminals.</summary>
    public bool IsSplit => _pane != null;

    /// <summary>The file panel opens (true) / closes, taking / giving back this many pixels (split pane: see KeepSplitRatio).</summary>
    public event Action<bool, double>? FilesToggled;

    /// <summary>
    /// Side by side, the right pane opened or closed its file panel: the two terminals get narrower / wider
    /// together, keeping their proportion (instead of only the right one losing the room).
    /// </summary>
    void KeepSplitRatio(bool opened, double panel)
    {
        if (_paneWrap == null || _area.ColumnDefinitions.Count != 3) return;
        double left = _web.Bounds.Width, right = _paneWrap.Bounds.Width, total = left + right;
        if (left < 1 || total <= panel + 300) return;
        double terminals = opened ? total : total - panel;   // terminal room now
        double after = opened ? total - panel : total;       // terminal room afterwards
        double newLeft = left / terminals * after;
        _area.ColumnDefinitions[0].Width = new GridLength(newLeft, GridUnitType.Star);
        _area.ColumnDefinitions[2].Width = new GridLength(total - newLeft, GridUnitType.Star);
    }

    /// <summary>User name of the last successful login (may differ from the session's, if it was asked).</summary>
    public string? LoginUser => _creds?.User;

    /// <summary>The terminal page got the keyboard focus.</summary>
    public event Action? Focused;

    /// <summary>The focus moved between the two halves of a split tab.</summary>
    public event Action? FocusedPaneChanged;

    /// <summary>A split pane was created: the main window wires its events (shortcuts).</summary>
    public event Action<TerminalView>? PaneCreated;

    public void Split(SessionEntry session, bool vertical)
    {
        if (IsPane || _pane != null || _disposed) return;
        // The same server: the pane shares this connection (a second shell, no new login).
        var pane = new TerminalView(session) { IsPane = true, ShareFrom = session.Id == Session.Id ? this : null };
        _pane = pane;
        _titleMain = MakeTitle(Session.Name, null);
        _titlePane = MakeTitle(session.Name, () => _ = CloseSplit(ask: true));
        _paneWrap = new DockPanel();
        DockPanel.SetDock(_titlePane, Dock.Top);
        _paneWrap.Children.Add(_titlePane);
        _paneWrap.Children.Add(pane);
        _paneSplitter = new GridSplitter { Background = Brushes.Transparent };

        _area.RowDefinitions.Clear();
        _area.ColumnDefinitions.Clear();
        if (!vertical)
        {
            // [title | web] | splitter | [pane]
            _area.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            _area.RowDefinitions.Add(new RowDefinition(1, GridUnitType.Star));
            _area.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 150 });
            _area.ColumnDefinitions.Add(new ColumnDefinition(5, GridUnitType.Pixel));
            _area.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 150 });
            Place(_titleMain, 0, 0);
            Place(_web, 1, 0);
            Place(_paneSplitter, 0, 1, rowSpan: 2);
            Place(_paneWrap, 0, 2, rowSpan: 2);
            _paneSplitter.ResizeDirection = GridResizeDirection.Columns;
        }
        else
        {
            // title / web / splitter / [pane]
            _area.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            _area.RowDefinitions.Add(new RowDefinition(1, GridUnitType.Star) { MinHeight = 80 });
            _area.RowDefinitions.Add(new RowDefinition(5, GridUnitType.Pixel));
            _area.RowDefinitions.Add(new RowDefinition(1, GridUnitType.Star) { MinHeight = 80 });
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
        if (!vertical) pane.FilesToggled += KeepSplitRatio;
        PaneCreated?.Invoke(pane);
        SetFocusedPane(pane);
    }

    static void Place(Control el, int row, int col, int rowSpan = 1)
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
                Content = "✕", FontSize = 10, Padding = new Thickness(4, 0), Margin = new Thickness(6, 0, 0, 0),
                Background = Brushes.Transparent, BorderThickness = new Thickness(0)
            };
            ToolTip.SetTip(x, Loc.T("Split_Close"));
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
        if (_titleMain != null) _titleMain.Background = ReferenceEquals(v, this) ? ActiveTitle : Brushes.Transparent;
        if (_titlePane != null) _titlePane.Background = ReferenceEquals(v, _pane) ? ActiveTitle : Brushes.Transparent;
        if (changed) FocusedPaneChanged?.Invoke();
    }

    /// <summary>Closes the second terminal of the tab.</summary>
    public async Task CloseSplit(bool ask)
    {
        var p = _pane;
        if (p == null) return;
        if (ask && p.State == TabState.Connected &&
            !await Dialogs.Confirm(AppInfo.Name, Loc.T("Confirm_CloseTab", p.Session.Name), owner: Owner))
            return;
        if (!ReferenceEquals(_pane, p)) return;
        _pane = null;
        _area.Children.Remove(_paneWrap!);
        _area.Children.Remove(_paneSplitter!);
        _area.Children.Remove(_titleMain!);
        p.Dispose();
        _paneWrap = null; _paneSplitter = null; _titleMain = null; _titlePane = null;
        _area.RowDefinitions.Clear();
        _area.ColumnDefinitions.Clear();
        Place(_web, 0, 0);
        _focusedPane = this;
        FocusedPaneChanged?.Invoke();
        FocusTerminal();
    }

    /// <summary>Repaints the terminal (and the split pane): after switching windows or tabs.</summary>
    /// <summary>Sends the current keyboard shortcuts to the page (also to the split pane).</summary>
    public void ApplyKeymap()
    {
        Post(new { t = "keys", map = Keymap.JsMap() });
        _pane?.ApplyKeymap();
    }

    public void Refresh()
    {
        Post(new { t = "refresh" });
        _pane?.Refresh();
    }

    // ---------- AI assistant ----------

    public bool AiVisible => _ai?.IsVisible == true;

    public void ToggleAi()
    {
        if (AiVisible)
        {
            _aiWidth = _aiCol.ActualWidth;
            _ai!.IsVisible = false;
            _aiSplitter.IsVisible = false;
            _aiSplitCol.Width = new GridLength(0);
            _aiCol.MinWidth = 0;
            _aiCol.Width = new GridLength(0);
            FocusTerminal();
            return;
        }
        if (_ai == null)
        {
            _ai = new AiPanel(this);
            SetColumn(_ai, 4);
            Children.Add(_ai);
        }
        _ai.IsVisible = true;
        _aiSplitter.IsVisible = true;
        _aiSplitCol.Width = new GridLength(5);
        _aiCol.MinWidth = 300;
        _aiCol.Width = new GridLength(Math.Max(300, _aiWidth));
        _ai.Activate();
    }

    /// <summary>The text selected in the terminal ("" when nothing).</summary>
    public async Task<string> GetSelectionAsync()
    {
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _selWait = tcs;
        Post(new { t = "getsel" });
        var done = await Task.WhenAny(tcs.Task, Task.Delay(1500));
        _selWait = null;
        return done == tcs.Task ? tcs.Task.Result : "";
    }

    /// <summary>
    /// Types a suggested command at the prompt WITHOUT Enter: the user reads it and runs it himself.
    /// Several lines would run at once in most shells, so they are confirmed first (like a paste).
    /// </summary>
    public async Task InsertCommandAsync(string text)
    {
        if (State != TabState.Connected) return;
        text = StripControl(text, out bool stripped);
        text = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim('\n', ' ', '\t');
        if (text.Length == 0) return;
        var lines = text.Split('\n');
        // Several lines run at once; with broadcast it goes into every marked tab; hidden control
        // characters were removed: in all these cases ask first.
        if (lines.Length > 1 || InBroadcast || stripped)
        {
            var msg = lines.Length > 1 ? Loc.T(InBroadcast ? "Paste_ConfirmBc" : "Paste_Confirm", lines.Length, Preview(text))
                    : InBroadcast ? Loc.T("Ai_InsertBc", Preview(text))
                    : Loc.T("Paste_Stripped", Preview(text));
            if (stripped && lines.Length > 1) msg = Loc.T("Paste_StrippedNote") + "\n\n" + msg;
            if (!await Dialogs.Confirm(Loc.T("Paste_Title"), msg, warning: true, owner: Owner)) return;
            if (State != TabState.Connected) return;
        }
        Post(new { t = "paste", d = text });
        FocusTerminal();
    }

    /// <summary>The remote OS and shell (asked once per tab), or null. Only used when the user allowed it.</summary>
    public async Task<string?> RemoteSystemAsync()
    {
        if (_remoteSystemAsked) return _remoteSystem;
        if (_conn is not SshConnection sc || State != TabState.Connected) return null;
        _remoteSystemAsked = true;
        _remoteSystem = await Task.Run(() => { try { return sc.DescribeSystem(); } catch { return null; } });
        return _remoteSystem;
    }

    public void FocusTerminal()
    {
        _web.Focus();
        Post(new { t = "focus" });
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
        CancelAutoReconnect();
        StopLog();
        _disposed = true;
        AppTheme.Changed -= OnThemeChanged;
        _files?.Dispose();
        _ai?.Dispose();
        _vnc?.Dispose();
        VncDropTunnel();
        _pane?.Dispose();
        _creds = null;
        _conn?.Dispose();
        _conn = null;
    }
}
