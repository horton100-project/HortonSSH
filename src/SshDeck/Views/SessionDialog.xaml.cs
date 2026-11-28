using System.Windows;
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
            .Where(s => s.Id != entry.Id)
            .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(s => new JumpChoice(s.Id, $"{s.Name}  ({(s.User.Length > 0 ? s.User + "@" : "")}{s.Host}:{s.Port})")));
        JumpBox.ItemsSource = jumps;
        JumpBox.SelectedIndex = Math.Max(0, jumps.FindIndex(j => j.Id == entry.JumpSessionId));

        UpdateAuthFields();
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
        if (host.Length == 0) { Warn("Session_ErrHost"); HostBox.Focus(); return; }
        if (!int.TryParse(PortBox.Text.Trim(), out var port) || port < 1 || port > 65535) { Warn("Session_ErrPort"); PortBox.Focus(); return; }
        bool key = AuthKey.IsChecked == true;
        if (key && KeyBox.Text.Trim().Length == 0) { Warn("Session_ErrKey"); KeyBox.Focus(); return; }
        if (!int.TryParse(KeepAliveBox.Text.Trim(), out var keepAlive) || keepAlive < 0 || keepAlive > 3600)
        { Warn("Session_ErrKeepAlive"); KeepAliveBox.Focus(); return; }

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
            : string.Join(", ", _tunnels.Select(t => t.Kind == TunnelKind.Dynamic
                ? $"{t.LocalPort} SOCKS"
                : $"{t.LocalPort} → {t.RemoteHost}:{t.RemotePort}"));
        TunnelSummary.ToolTip = _tunnels.Count == 0 ? null : string.Join("\n", _tunnels);
    }

    void Warn(string key) => MessageBox.Show(this, Loc.T(key), Title, MessageBoxButton.OK, MessageBoxImage.Warning);
}
