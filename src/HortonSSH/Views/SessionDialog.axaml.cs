using System.IO;
using System.IO.Ports;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using HortonSSH.Models;
using HortonSSH.Services;

namespace HortonSSH.Views;

public partial class SessionDialog : Window
{
    public SessionEntry Result { get; }
    readonly string _origHost;

    List<TunnelEntry> _tunnels;
    bool _ready;

    /// <summary>Shows the dialog. Returns the edited copy, or null when cancelled.</summary>
    public static async Task<SessionEntry?> Ask(Window owner, SessionEntry entry)
    {
        var d = new SessionDialog(entry);
        return await d.ShowDialog<bool>(owner) ? d.Result : null;
    }

    public SessionDialog() : this(new SessionEntry()) { } // for the XAML previewer

    public SessionDialog(SessionEntry entry)
    {
        InitializeComponent();
        Result = entry.Clone();
        _origHost = entry.Host;
        _tunnels = Result.Tunnels.Select(t => t.Clone()).ToList();
        UpdateTunnelSummary();

        NameBox.Text = entry.Name;
        _icon = SessionIcons.Shape(entry.Icon) != null ? entry.Icon : null;
        ShowIcon();
        GroupBox.ItemsSource = AppData.SessionGroups().ToList();
        GroupBox.Text = entry.Group;
        HostBox.Text = entry.Host;
        PortBox.Text = entry.Port.ToString();
        UserBox.Text = entry.User;
        KeyBox.Text = entry.KeyPath ?? "";
        NotesBox.Text = entry.Notes ?? "";
        StartupBox.Text = entry.StartupCommand ?? "";
        LogBox.IsChecked = entry.LogToFile;
        AutoReconnectBox.IsChecked = entry.AutoReconnect;
        UseAgentBox.IsChecked = entry.UseAgent;
        AiDisabledBox.IsChecked = entry.AiDisabled;
        LegacyBox.IsChecked = entry.LegacyAlgorithms;
        PasteWarnBox.IsChecked = !entry.NoPasteWarning;
        UseAgentBox.IsVisible = AppData.Settings.AutoKeys; // the global switch (Tools menu) is off: nothing to choose here
        KeepAliveBox.Text = entry.KeepAliveSeconds.ToString();
        AuthPassword.IsChecked = entry.Auth == AuthKind.Password;
        AuthKey.IsChecked = entry.Auth == AuthKind.PrivateKey;

        ForgetPassword.IsVisible = entry.ProtectedPassword != null || entry.ProtectedKeyPassphrase != null;
        if (!Secrets.CanSave)
        {
            // No password store on this computer: passwords are asked at every login.
            PasswordBox.IsEnabled = ProxyPassBox.IsEnabled = false;
            PasswordHint.Text = Loc.T("Session_NoStore");
        }

        var jumps = new List<JumpChoice> { new(null, Loc.T("Jump_None")) };
        jumps.AddRange(AppData.Sessions
            .Where(s => s.Id != entry.Id && !s.IsSerial && !s.IsVnc)
            .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(s => new JumpChoice(s.Id, $"{s.Name}  ({(s.User.Length > 0 ? s.User + "@" : "")}{s.Host}:{s.Port})")));
        JumpBox.ItemsSource = jumps;
        JumpBox.SelectedIndex = Math.Max(0, jumps.FindIndex(j => j.Id == entry.JumpSessionId));

        // Serial settings
        FillPorts(entry.ComPort);
        BaudBox.ItemsSource = new[] { "1200", "2400", "4800", "9600", "19200", "38400", "57600", "115200", "230400", "460800", "921600" };
        BaudBox.Text = entry.BaudRate.ToString();
        var dataBits = new[] { "8", "7", "6", "5" };
        DataBitsBox.ItemsSource = dataBits;
        DataBitsBox.SelectedIndex = Math.Max(0, Array.IndexOf(dataBits, entry.DataBits.ToString()));
        Fill(ParityBox, entry.Parity,
            new Choice<Parity>(Parity.None, Loc.T("Par_None")), new Choice<Parity>(Parity.Even, Loc.T("Par_Even")),
            new Choice<Parity>(Parity.Odd, Loc.T("Par_Odd")), new Choice<Parity>(Parity.Mark, "Mark"), new Choice<Parity>(Parity.Space, "Space"));
        Fill(StopBitsBox, entry.StopBits,
            new Choice<StopBits>(StopBits.One, "1"), new Choice<StopBits>(StopBits.OnePointFive, "1,5"), new Choice<StopBits>(StopBits.Two, "2"));
        Fill(FlowBox, entry.Handshake,
            new Choice<Handshake>(Handshake.None, Loc.T("Flow_None")),
            new Choice<Handshake>(Handshake.XOnXOff, Loc.T("Flow_Xon")),
            new Choice<Handshake>(Handshake.RequestToSend, Loc.T("Flow_Rts")));
        Fill(ProxyTypeBox, entry.ProxyType,
            new Choice<ProxyKind>(ProxyKind.None, Loc.T("Proxy_None")), new Choice<ProxyKind>(ProxyKind.Http, "HTTP"),
            new Choice<ProxyKind>(ProxyKind.Socks5, "SOCKS5"), new Choice<ProxyKind>(ProxyKind.Socks4, "SOCKS4"));
        ProxyHostBox.Text = entry.ProxyHost;
        ProxyPortBox.Text = entry.ProxyPort.ToString();
        ProxyUserBox.Text = entry.ProxyUser;

        ProtoSsh.IsChecked = !entry.IsSerial && !entry.IsVnc;
        ProtoSerial.IsChecked = entry.IsSerial;
        ProtoVnc.IsChecked = entry.IsVnc;
        VncViewOnlyBox.IsChecked = entry.VncViewOnly;
        // VNC: its SSH session (files, tunnel) and the picture settings
        var sshChoices = new List<JumpChoice> { new(null, Loc.T("Vnc_SshNone")) };
        sshChoices.AddRange(AppData.Sessions
            .Where(s => s.Id != entry.Id && !s.IsSerial && !s.IsVnc)
            .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(s => new JumpChoice(s.Id, $"{s.Name}  ({(s.User.Length > 0 ? s.User + "@" : "")}{s.Host}:{s.Port})")));
        VncSshBox.ItemsSource = sshChoices;
        VncSshBox.SelectedIndex = Math.Max(0, sshChoices.FindIndex(j => j.Id == entry.VncViaSessionId));
        VncTunnelBox.IsChecked = entry.VncTunnel;
        Fill(VncQualityBox, entry.VncQuality,
            new Choice<int>(0, Loc.T("Vnc_QLan")), new Choice<int>(1, Loc.T("Vnc_QBalanced")),
            new Choice<int>(2, Loc.T("Vnc_QSlow")), new Choice<int>(3, Loc.T("Vnc_QCustom")));
        VncJpegSlider.Value = Math.Clamp(entry.VncJpeg, 0, 9);
        VncCompSlider.Value = Math.Clamp(entry.VncCompression, 0, 9);
        VncResizeBox.IsChecked = entry.VncResizeRemote;
        VncNoClipBox.IsChecked = entry.VncNoClipboard;
        VncSharedBox.IsChecked = entry.VncShared;
        VncDropBox.Text = entry.VncDropFolder ?? "";
        void UpdateVncFields()
        {
            VncTunnelBox.IsEnabled = (VncSshBox.SelectedItem as JumpChoice)?.Id != null;
            VncCustomPanel.IsVisible = Value(VncQualityBox, 1) == 3;
            VncJpegText.Text = ((int)VncJpegSlider.Value).ToString();
            VncCompText.Text = ((int)VncCompSlider.Value).ToString();
        }
        VncSshBox.SelectionChanged += (_, _) => UpdateVncFields();
        VncQualityBox.SelectionChanged += (_, _) => UpdateVncFields();
        VncJpegSlider.ValueChanged += (_, _) => UpdateVncFields();
        VncCompSlider.ValueChanged += (_, _) => UpdateVncFields();
        UpdateVncFields();

        _ready = true;
        ProtoSsh.IsCheckedChanged += (_, _) => UpdateProtocol();
        ProtoSerial.IsCheckedChanged += (_, _) => UpdateProtocol();
        ProtoVnc.IsCheckedChanged += (_, _) => UpdateProtocol();
        AuthPassword.IsCheckedChanged += (_, _) => UpdateAuthFields();
        AuthKey.IsCheckedChanged += (_, _) => UpdateAuthFields();
        ProxyTypeBox.SelectionChanged += (_, _) => UpdateProxy();
        UpdateAuthFields();
        UpdateProtocol();
        UpdateProxy();
        Opened += (_, _) => (string.IsNullOrEmpty(entry.Name) ? NameBox : HostBox).Focus();
    }

    sealed record JumpChoice(Guid? Id, string Name) { public override string ToString() => Name; }
    sealed record Choice<T>(T Value, string Name) { public override string ToString() => Name; }

    static void Fill<T>(ComboBox box, T value, params Choice<T>[] items)
    {
        box.ItemsSource = items;
        box.SelectedIndex = Math.Max(0, Array.FindIndex(items, c => EqualityComparer<T>.Default.Equals(c.Value, value)));
    }

    static T Value<T>(ComboBox box, T fallback) => box.SelectedItem is Choice<T> c ? c.Value : fallback;

    string? _icon;

    void ShowIcon() => IconPick.Content = SessionIcons.Make(_icon, 18) ?? (object)"🖥";

    /// <summary>The icons in a menu under the button; the first item removes it.</summary>
    void IconPick_Click(object? sender, RoutedEventArgs e)
    {
        var flyout = new MenuFlyout();
        var none = new MenuItem { Header = Loc.T("Icon_None") };
        none.Click += (_, _) => { _icon = null; ShowIcon(); };
        flyout.Items.Add(none);
        foreach (var (key, _) in SessionIcons.All)
        {
            var k = key;
            var mi = new MenuItem { Header = Loc.T("Icon_" + k), Icon = SessionIcons.Make(k, 16) };
            mi.Click += (_, _) => { _icon = k; ShowIcon(); };
            flyout.Items.Add(mi);
        }
        flyout.ShowAt(IconPick);
    }

    /// <summary>The existing folders in a drop-down list under the ▾ button.</summary>
    void GroupPick_Click(object? sender, RoutedEventArgs e)
    {
        var flyout = new MenuFlyout();
        var none = new MenuItem { Header = Loc.T("Session_NoGroup") };
        none.Click += (_, _) => GroupBox.Text = "";
        flyout.Items.Add(none);
        foreach (var g in AppData.SessionGroups().Where(g => g.Length > 0))
        {
            var group = g;
            var mi = new MenuItem { Header = "📁 " + group };
            mi.Click += (_, _) => GroupBox.Text = group;
            flyout.Items.Add(mi);
        }
        flyout.ShowAt(GroupPick);
    }

    void UpdateAuthFields()
    {
        if (!_ready) return;
        bool key = AuthKey.IsChecked == true;
        KeyBox.IsEnabled = key;
        KeyBrowse.IsEnabled = key;
        UseAgentBox.IsEnabled = !key; // with a key file the file is used
        PasswordLabel.Text = Loc.T(key ? "Session_Passphrase" : "Session_Password");
    }

    void UpdateProxy()
    {
        if (!_ready) return;
        bool on = Value(ProxyTypeBox, ProxyKind.None) != ProxyKind.None;
        ProxyHostBox.IsEnabled = ProxyPortBox.IsEnabled = ProxyUserBox.IsEnabled = on;
        ProxyPassBox.IsEnabled = on && Secrets.CanSave;
    }

    // ---------- protocol (SSH / serial) ----------

    static readonly int[] SshOnlyRows = { 3, 4, 5, 6, 7, 8, 9, 10, 11 };

    // VNC uses host / port, user, password (and its hint row) of the SSH rows; the rest is SSH only.
    static readonly int[] VncRows = { 3, 4, 6, 8 };
    bool _wasVnc;

    void UpdateProtocol()
    {
        if (!_ready) return;
        bool serial = ProtoSerial.IsChecked == true;
        bool vnc = ProtoVnc.IsChecked == true;
        foreach (var el in Form.Children)
        {
            if (ReferenceEquals(el, SerialPanel) || ReferenceEquals(el, VncPanel)) continue;
            var row = Grid.GetRow(el);
            if (SshOnlyRows.Contains(row)) el.IsVisible = !serial && (!vnc || VncRows.Contains(row));
            else if (row == 12) el.IsVisible = !vnc; // startup command
        }
        SerialPanel.IsVisible = serial;
        VncPanel.IsVisible = vnc;
        KeepAlivePanel.IsVisible = !serial && !vnc;
        LogBox.IsVisible = !vnc;
        UseAgentBox.IsVisible = AppData.Settings.AutoKeys && !vnc;
        AiDisabledBox.IsVisible = LegacyBox.IsVisible = PasteWarnBox.IsVisible = !vnc;
        if (vnc)
        {
            AuthPassword.IsChecked = true; // VNC: a password (no key files)
            if ((PortBox.Text ?? "").Trim() == "22") PortBox.Text = "5900";
        }
        else if (_wasVnc && (PortBox.Text ?? "").Trim() == "5900") PortBox.Text = "22";
        _wasVnc = vnc;
    }

    void SerialRefresh_Click(object? sender, RoutedEventArgs e) => FillPorts(SelectedPort());

    /// <summary>Serial ports of this computer; on Windows with the driver name (e.g. "COM3  (Silabser0)").</summary>
    void FillPorts(string current)
    {
        var items = new List<string>();
        try
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (OperatingSystem.IsWindows())
            {
                // HKLM\HARDWARE\DEVICEMAP\SERIALCOMM: value name = driver device, data = "COM3"
                using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
                foreach (var n in k?.GetValueNames() ?? Array.Empty<string>())
                    if (k!.GetValue(n) is string com) map[com] = n.Split('\\').Last();
            }
            foreach (var p in SerialPort.GetPortNames().Distinct().OrderBy(p => p.Length).ThenBy(p => p))
                items.Add(map.TryGetValue(p, out var dev) ? $"{p}  ({dev})" : p);
        }
        catch { }
        SerialPortBox.ItemsSource = items;
        SerialPortBox.Text = !string.IsNullOrWhiteSpace(current) ? current
                           : items.Count > 0 ? items[0] : "";
    }

    string SelectedPort() =>
        (SerialPortBox.Text ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";

    async void KeyBrowse_Click(object? sender, RoutedEventArgs e)
    {
        var sshDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.T("Session_KeyFile"),
            AllowMultiple = false,
            SuggestedStartLocation = Directory.Exists(sshDir) ? await StorageProvider.TryGetFolderFromPathAsync(sshDir) : null
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) KeyBox.Text = path;
    }

    async void Tunnels_Click(object? sender, RoutedEventArgs e)
    {
        var name = (NameBox.Text ?? "").Trim();
        if (name.Length == 0) name = (HostBox.Text ?? "").Trim();
        var r = await TunnelsDialog.Ask(this, name, _tunnels);
        if (r == null) return;
        _tunnels = r;
        UpdateTunnelSummary();
    }

    void UpdateTunnelSummary()
    {
        TunnelSummary.Text = _tunnels.Count == 0
            ? Loc.T("Session_TunnelsNone")
            : string.Join(", ", _tunnels.Select(t => t.Kind switch
            {
                TunnelKind.Dynamic => $"{t.LocalPort} SOCKS",
                TunnelKind.Remote => $"-R {t.LocalPort} → {t.RemoteHost}:{t.RemotePort}",
                _ => $"{t.LocalPort} → {t.RemoteHost}:{t.RemotePort}"
            }));
    }

    void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);

    async void Save_Click(object? sender, RoutedEventArgs e)
    {
        var name = (NameBox.Text ?? "").Trim();
        var host = (HostBox.Text ?? "").Trim();
        string notes = NotesBox.Text ?? "", startup = StartupBox.Text ?? "";

        if (ProtoSerial.IsChecked == true)
        {
            var comPort = SelectedPort();
            if (OperatingSystem.IsWindows()) comPort = comPort.ToUpperInvariant();
            if (comPort.Length == 0) { await Warn("Serial_ErrPort"); SerialPortBox.Focus(); return; }
            if (!int.TryParse((BaudBox.Text ?? "").Trim(), out var baud) || baud < 50 || baud > 4_000_000) { await Warn("Serial_ErrBaud"); BaudBox.Focus(); return; }

            Result.Protocol = ConnProtocol.Serial;
            Result.ComPort = comPort;
            Result.BaudRate = baud;
            Result.DataBits = int.Parse(DataBitsBox.SelectedItem as string ?? "8");
            Result.Parity = Value(ParityBox, Parity.None);
            Result.StopBits = Value(StopBitsBox, StopBits.One);
            Result.Handshake = Value(FlowBox, Handshake.None);
            Result.Name = name.Length > 0 ? name : comPort;
            Result.Icon = _icon;
            Result.Group = (GroupBox.Text ?? "").Trim();
            Result.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
            Result.StartupCommand = string.IsNullOrWhiteSpace(startup) ? null : startup.TrimEnd();
            Result.LogToFile = LogBox.IsChecked == true;
            Result.AutoReconnect = AutoReconnectBox.IsChecked == true;
            Result.JumpSessionId = null;
            Result.Tunnels = new();
            Close(true);
            return;
        }
        if (host.Length == 0) { await Warn("Session_ErrHost"); HostBox.Focus(); return; }
        if (!int.TryParse((PortBox.Text ?? "").Trim(), out var port) || port < 1 || port > 65535) { await Warn("Session_ErrPort"); PortBox.Focus(); return; }

        if (ProtoVnc.IsChecked == true)
        {
            Result.Protocol = ConnProtocol.Vnc;
            Result.Name = name.Length > 0 ? name : host;
            Result.Icon = _icon;
            Result.Group = (GroupBox.Text ?? "").Trim();
            Result.Host = host;
            Result.Port = port;
            Result.User = (UserBox.Text ?? "").Trim();
            Result.Auth = AuthKind.Password;
            Result.KeyPath = null;
            Result.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
            Result.JumpSessionId = null;
            Result.Tunnels = new();
            Result.StartupCommand = null;
            Result.LogToFile = false;
            Result.AutoReconnect = AutoReconnectBox.IsChecked == true;
            Result.ProxyType = ProxyKind.None;
            Result.VncViewOnly = VncViewOnlyBox.IsChecked == true;
            Result.VncViaSessionId = (VncSshBox.SelectedItem as JumpChoice)?.Id;
            Result.VncTunnel = VncTunnelBox.IsChecked == true;
            Result.VncQuality = Value(VncQualityBox, 1);
            Result.VncJpeg = (int)VncJpegSlider.Value;
            Result.VncCompression = (int)VncCompSlider.Value;
            Result.VncResizeRemote = VncResizeBox.IsChecked == true;
            Result.VncNoClipboard = VncNoClipBox.IsChecked == true;
            Result.VncShared = VncSharedBox.IsChecked == true;
            var drop = (VncDropBox.Text ?? "").Trim().Replace('\\', '/').TrimEnd('/');
            Result.VncDropFolder = drop.Length == 0 ? null : drop.StartsWith('/') ? drop : "/" + drop;
            // Another address: tell again that a connection without SSH is not encrypted
            if (!string.Equals(Result.Host, _origHost, StringComparison.OrdinalIgnoreCase)) Result.VncPlainOk = false;
            if (ForgetPassword.IsChecked == true) Result.ProtectedPassword = null;
            var vpw = PasswordBox.Text ?? "";
            if (vpw.Length > 0) Result.ProtectedPassword = Secrets.Protect(vpw);
            Close(true);
            return;
        }

        bool key = AuthKey.IsChecked == true;
        if (key && (KeyBox.Text ?? "").Trim().Length == 0) { await Warn("Session_ErrKey"); KeyBox.Focus(); return; }
        if (!int.TryParse((KeepAliveBox.Text ?? "").Trim(), out var keepAlive) || keepAlive < 0 || keepAlive > 3600)
        { await Warn("Session_ErrKeepAlive"); KeepAliveBox.Focus(); return; }
        var proxyKind = Value(ProxyTypeBox, ProxyKind.None);
        int proxyPort = 0;
        if (proxyKind != ProxyKind.None)
        {
            if ((ProxyHostBox.Text ?? "").Trim().Length == 0) { await Warn("Session_ErrProxyHost"); ProxyHostBox.Focus(); return; }
            if (!int.TryParse((ProxyPortBox.Text ?? "").Trim(), out proxyPort) || proxyPort < 1 || proxyPort > 65535)
            { await Warn("Session_ErrPort"); ProxyPortBox.Focus(); return; }
        }

        Result.Protocol = ConnProtocol.Ssh;
        Result.VncViewOnly = false;
        Result.Name = name.Length > 0 ? name : host;
        Result.Icon = _icon;
        Result.Group = (GroupBox.Text ?? "").Trim();
        Result.Host = host;
        Result.Port = port;
        Result.User = (UserBox.Text ?? "").Trim();
        Result.Auth = key ? AuthKind.PrivateKey : AuthKind.Password;
        Result.KeyPath = key ? (KeyBox.Text ?? "").Trim() : null;
        Result.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        Result.JumpSessionId = (JumpBox.SelectedItem as JumpChoice)?.Id;
        Result.Tunnels = _tunnels;
        Result.StartupCommand = string.IsNullOrWhiteSpace(startup) ? null : startup.TrimEnd();
        Result.LogToFile = LogBox.IsChecked == true;
        Result.AutoReconnect = AutoReconnectBox.IsChecked == true;
        Result.UseAgent = UseAgentBox.IsChecked == true;
        Result.AiDisabled = AiDisabledBox.IsChecked == true;
        Result.LegacyAlgorithms = LegacyBox.IsChecked == true;
        Result.NoPasteWarning = PasteWarnBox.IsChecked != true;
        Result.KeepAliveSeconds = keepAlive;
        Result.ProxyType = proxyKind;
        if (proxyKind != ProxyKind.None)
        {
            Result.ProxyHost = (ProxyHostBox.Text ?? "").Trim();
            Result.ProxyPort = proxyPort;
            Result.ProxyUser = (ProxyUserBox.Text ?? "").Trim();
            // Empty box = keep the saved proxy password; typed = encrypt and replace.
            var pp = ProxyPassBox.Text ?? "";
            if (pp.Length > 0) Result.ProtectedProxyPassword = Secrets.Protect(pp);
            if (Result.ProxyUser.Length == 0) Result.ProtectedProxyPassword = null;
        }

        if (ForgetPassword.IsChecked == true)
        {
            Result.ProtectedPassword = null;
            Result.ProtectedKeyPassphrase = null;
        }

        // Empty box = keep what was saved before. Typed value = encrypt and replace.
        var pw = PasswordBox.Text ?? "";
        if (pw.Length > 0)
        {
            if (key) Result.ProtectedKeyPassphrase = Secrets.Protect(pw);
            else Result.ProtectedPassword = Secrets.Protect(pw);
        }

        Close(true);
    }

    Task Warn(string key) => Dialogs.Message(Title ?? "", Loc.T(key), this);
}
