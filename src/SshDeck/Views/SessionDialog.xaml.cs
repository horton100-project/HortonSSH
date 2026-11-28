using System.IO.Ports;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SshDeck.Models;
using SshDeck.Services;

namespace SshDeck.Views;

public partial class SessionDialog : Window
{
    public SessionEntry Result { get; }

    List<TunnelEntry> _tunnels;

    public SessionDialog(SessionEntry entry)
    {
        InitializeComponent();
        Result = entry.Clone();
        _tunnels = Result.Tunnels.Select(t => t.Clone()).ToList();
        UpdateTunnelSummary();

        NameBox.Text = entry.Name;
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
        KeepAliveBox.Text = entry.KeepAliveSeconds.ToString();
        AuthPassword.IsChecked = entry.Auth == AuthKind.Password;
        AuthKey.IsChecked = entry.Auth == AuthKind.PrivateKey;

        bool hasSaved = entry.ProtectedPassword != null || entry.ProtectedKeyPassphrase != null;
        ForgetPassword.Visibility = hasSaved ? Visibility.Visible : Visibility.Collapsed;

        var jumps = new List<JumpChoice> { new(null, Loc.T("Jump_None")) };
        jumps.AddRange(AppData.Sessions
            .Where(s => s.Id != entry.Id && !s.IsSerial)
            .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(s => new JumpChoice(s.Id, $"{s.Name}  ({(s.User.Length > 0 ? s.User + "@" : "")}{s.Host}:{s.Port})")));
        JumpBox.ItemsSource = jumps;
        JumpBox.SelectedIndex = Math.Max(0, jumps.FindIndex(j => j.Id == entry.JumpSessionId));

        // Serial settings
        FillPorts(entry.ComPort);
        BaudBox.ItemsSource = new[] { "1200", "2400", "4800", "9600", "19200", "38400", "57600", "115200", "230400", "460800", "921600" };
        BaudBox.Text = entry.BaudRate.ToString();
        DataBitsBox.ItemsSource = new[] { "8", "7", "6", "5" };
        DataBitsBox.SelectedItem = entry.DataBits.ToString();
        if (DataBitsBox.SelectedIndex < 0) DataBitsBox.SelectedIndex = 0;
        ParityBox.ItemsSource = new[]
        {
            new Choice<Parity>(Parity.None, Loc.T("Par_None")), new Choice<Parity>(Parity.Even, Loc.T("Par_Even")),
            new Choice<Parity>(Parity.Odd, Loc.T("Par_Odd")), new Choice<Parity>(Parity.Mark, "Mark"), new Choice<Parity>(Parity.Space, "Space")
        };
        Select(ParityBox, entry.Parity);
        StopBitsBox.ItemsSource = new[]
        {
            new Choice<StopBits>(StopBits.One, "1"), new Choice<StopBits>(StopBits.OnePointFive, "1,5"), new Choice<StopBits>(StopBits.Two, "2")
        };
        Select(StopBitsBox, entry.StopBits);
        FlowBox.ItemsSource = new[]
        {
            new Choice<Handshake>(Handshake.None, Loc.T("Flow_None")),
            new Choice<Handshake>(Handshake.XOnXOff, Loc.T("Flow_Xon")),
            new Choice<Handshake>(Handshake.RequestToSend, Loc.T("Flow_Rts"))
        };
        Select(FlowBox, entry.Handshake);
        ProxyTypeBox.ItemsSource = new[]
        {
            new Choice<ProxyKind>(ProxyKind.None, Loc.T("Proxy_None")), new Choice<ProxyKind>(ProxyKind.Http, "HTTP"),
            new Choice<ProxyKind>(ProxyKind.Socks5, "SOCKS5"), new Choice<ProxyKind>(ProxyKind.Socks4, "SOCKS4")
        };
        Select(ProxyTypeBox, entry.ProxyType);
        ProxyHostBox.Text = entry.ProxyHost;
        ProxyPortBox.Text = entry.ProxyPort.ToString();
        ProxyUserBox.Text = entry.ProxyUser;
        UpdateProxy();

        ProtoSsh.IsChecked = !entry.IsSerial;
        ProtoSerial.IsChecked = entry.IsSerial;

        UpdateAuthFields();
        UpdateProtocol();
        Loaded += (_, _) => (string.IsNullOrEmpty(entry.Name) ? NameBox : HostBox).Focus();
    }

    void Auth_Changed(object sender, RoutedEventArgs e) => UpdateAuthFields();

    void UpdateAuthFields()
    {
        if (KeyBox == null) return; // during InitializeComponent
        bool key = AuthKey.IsChecked == true;
        KeyBox.IsEnabled = key;
        KeyBrowse.IsEnabled = key;
        PasswordLabel.Text = Loc.T(key ? "Session_Passphrase" : "Session_Password");
    }

    void KeyBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = Loc.T("Session_KeyFilter") + "|*.ppk;id_*;*.pem;*.key|*.*|*.*",
            InitialDirectory = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh")
        };
        if (dlg.ShowDialog(this) == true) KeyBox.Text = dlg.FileName;
    }

    void Save_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        var host = HostBox.Text.Trim();

        if (ProtoSerial.IsChecked == true)
        {
            var comPort = SelectedPort().ToUpperInvariant();
            if (comPort.Length == 0) { Warn("Serial_ErrPort"); SerialPortBox.Focus(); return; }
            if (!int.TryParse(BaudBox.Text.Trim(), out var baud) || baud < 50 || baud > 4_000_000) { Warn("Serial_ErrBaud"); BaudBox.Focus(); return; }

            Result.Protocol = ConnProtocol.Serial;
            Result.ComPort = comPort;
            Result.BaudRate = baud;
            Result.DataBits = int.Parse((string)DataBitsBox.SelectedItem);
            Result.Parity = ((Choice<Parity>)ParityBox.SelectedItem).Value;
            Result.StopBits = ((Choice<StopBits>)StopBitsBox.SelectedItem).Value;
            Result.Handshake = ((Choice<Handshake>)FlowBox.SelectedItem).Value;
            Result.Name = name.Length > 0 ? name : comPort;
            Result.Group = GroupBox.Text.Trim();
            Result.Notes = string.IsNullOrWhiteSpace(NotesBox.Text) ? null : NotesBox.Text.Trim();
            Result.StartupCommand = string.IsNullOrWhiteSpace(StartupBox.Text) ? null : StartupBox.Text.TrimEnd();
            Result.LogToFile = LogBox.IsChecked == true;
            Result.AutoReconnect = AutoReconnectBox.IsChecked == true;
            Result.JumpSessionId = null;
            Result.Tunnels = new();
            DialogResult = true;
            return;
        }
        if (host.Length == 0) { Warn("Session_ErrHost"); HostBox.Focus(); return; }
        if (!int.TryParse(PortBox.Text.Trim(), out var port) || port < 1 || port > 65535) { Warn("Session_ErrPort"); PortBox.Focus(); return; }
        bool key = AuthKey.IsChecked == true;
        if (key && KeyBox.Text.Trim().Length == 0) { Warn("Session_ErrKey"); KeyBox.Focus(); return; }
        if (!int.TryParse(KeepAliveBox.Text.Trim(), out var keepAlive) || keepAlive < 0 || keepAlive > 3600)
        { Warn("Session_ErrKeepAlive"); KeepAliveBox.Focus(); return; }
        var proxyKind = (ProxyTypeBox.SelectedItem as Choice<ProxyKind>)?.Value ?? ProxyKind.None;
        int proxyPort = 0;
        if (proxyKind != ProxyKind.None)
        {
            if (ProxyHostBox.Text.Trim().Length == 0) { Warn("Session_ErrProxyHost"); ProxyHostBox.Focus(); return; }
            if (!int.TryParse(ProxyPortBox.Text.Trim(), out proxyPort) || proxyPort < 1 || proxyPort > 65535)
            { Warn("Session_ErrPort"); ProxyPortBox.Focus(); return; }
        }

        Result.Protocol = ConnProtocol.Ssh;
        Result.Name = name.Length > 0 ? name : host;
        Result.Group = GroupBox.Text.Trim();
        Result.Host = host;
        Result.Port = port;
        Result.User = UserBox.Text.Trim();
        Result.Auth = key ? AuthKind.PrivateKey : AuthKind.Password;
        Result.KeyPath = key ? KeyBox.Text.Trim() : null;
        Result.Notes = string.IsNullOrWhiteSpace(NotesBox.Text) ? null : NotesBox.Text.Trim();
        Result.JumpSessionId = (JumpBox.SelectedItem as JumpChoice)?.Id;
        Result.Tunnels = _tunnels;
        Result.StartupCommand = string.IsNullOrWhiteSpace(StartupBox.Text) ? null : StartupBox.Text.TrimEnd();
        Result.LogToFile = LogBox.IsChecked == true;
        Result.AutoReconnect = AutoReconnectBox.IsChecked == true;
        Result.KeepAliveSeconds = keepAlive;
        Result.ProxyType = proxyKind;
        if (proxyKind != ProxyKind.None)
        {
            Result.ProxyHost = ProxyHostBox.Text.Trim();
            Result.ProxyPort = proxyPort;
            Result.ProxyUser = ProxyUserBox.Text.Trim();
            // Empty box = keep the saved proxy password; typed = encrypt and replace.
            if (ProxyPassBox.Password.Length > 0) Result.ProtectedProxyPassword = Secrets.Protect(ProxyPassBox.Password);
            if (Result.ProxyUser.Length == 0) Result.ProtectedProxyPassword = null;
        }

        if (ForgetPassword.IsChecked == true)
        {
            Result.ProtectedPassword = null;
            Result.ProtectedKeyPassphrase = null;
        }

        // Empty box = keep what was saved before. Typed value = encrypt with DPAPI and replace.
        if (PasswordBox.Password.Length > 0)
        {
            if (key) Result.ProtectedKeyPassphrase = Secrets.Protect(PasswordBox.Password);
            else Result.ProtectedPassword = Secrets.Protect(PasswordBox.Password);
        }

        DialogResult = true;
    }

    sealed record JumpChoice(Guid? Id, string Name);
    sealed record Choice<T>(T Value, string Name);

    static void Select<T>(ComboBox box, T value)
    {
        var items = box.ItemsSource.Cast<Choice<T>>().ToList();
        var i = items.FindIndex(c => EqualityComparer<T>.Default.Equals(c.Value, value));
        box.SelectedIndex = Math.Max(0, i);
    }

    // ---------- protocol (SSH / serial) ----------

    static readonly int[] SshOnlyRows = { 3, 4, 5, 6, 7, 8, 9, 10, 11 };

    void Proto_Changed(object sender, RoutedEventArgs e) => UpdateProtocol();

    void ProxyType_Changed(object sender, SelectionChangedEventArgs e) => UpdateProxy();

    void UpdateProxy()
    {
        if (ProxyHostBox == null || ProxyPassBox == null) return; // during InitializeComponent
        bool on = (ProxyTypeBox.SelectedItem as Choice<ProxyKind>)?.Value is { } k && k != ProxyKind.None;
        ProxyHostBox.IsEnabled = ProxyPortBox.IsEnabled = ProxyUserBox.IsEnabled = ProxyPassBox.IsEnabled = on;
    }

    void UpdateProtocol()
    {
        if (SerialPanel == null || KeepAlivePanel == null) return; // during InitializeComponent
        bool serial = ProtoSerial.IsChecked == true;
        foreach (UIElement el in Form.Children)
        {
            if (ReferenceEquals(el, SerialPanel)) continue;
            if (SshOnlyRows.Contains(Grid.GetRow(el)))
                el.Visibility = serial ? Visibility.Collapsed : Visibility.Visible;
        }
        SerialPanel.Visibility = serial ? Visibility.Visible : Visibility.Collapsed;
        KeepAlivePanel.Visibility = serial ? Visibility.Collapsed : Visibility.Visible;
    }

    void SerialRefresh_Click(object sender, RoutedEventArgs e) => FillPorts(SelectedPort());

    /// <summary>COM ports of this PC, with the driver name if Windows knows it (e.g. "COM3  (Silabser0)").</summary>
    void FillPorts(string current)
    {
        var items = new List<string>();
        try
        {
            // HKLM\HARDWARE\DEVICEMAP\SERIALCOMM: value name = driver device, data = "COM3"
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM"))
            {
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

    void Tunnels_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim().Length > 0 ? NameBox.Text.Trim() : HostBox.Text.Trim();
        var r = TunnelsDialog.Ask(this, name, _tunnels);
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
        TunnelSummary.ToolTip = _tunnels.Count == 0 ? null : string.Join("\n", _tunnels);
    }

    void Warn(string key) => MessageBox.Show(this, Loc.T(key), Title, MessageBoxButton.OK, MessageBoxImage.Warning);
}
