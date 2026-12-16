using System.IO.Ports;
using System.Text.Json.Serialization;
using HortonSSH.Services;
namespace HortonSSH.Models;

public enum ConnProtocol
{
    Ssh = 0,
    /// <summary>COM port console (router, switch).</summary>
    Serial = 1,
    /// <summary>Remote desktop (VNC / RFB), shown with noVNC.</summary>
    Vnc = 2
}

public enum AuthKind
{
    Password = 0,
    PrivateKey = 1
}

/// <summary>A saved SSH connection (like a PuTTY saved session).</summary>
public sealed class SessionEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Group { get; set; } = "";
    public string Host { get; set; } = "";
    public int Port { get; set; } = 22;
    public string User { get; set; } = "";
    public AuthKind Auth { get; set; } = AuthKind.Password;
    public string? KeyPath { get; set; }

    /// <summary>Password encrypted with Windows DPAPI (CurrentUser), base64. Null = not saved.</summary>
    public string? ProtectedPassword { get; set; }

    /// <summary>Passphrase of the private key, DPAPI protected. Null = not saved / no passphrase.</summary>
    public string? ProtectedKeyPassphrase { get; set; }

    public string? Notes { get; set; }

    /// <summary>Another saved session to log in through first (jump host / ProxyJump). Null = direct.</summary>
    public Guid? JumpSessionId { get; set; }

    List<TunnelEntry> _tunnels = new();

    /// <summary>Local port forwards (like ssh -L / PuTTY "Tunnels"), started when the terminal logs in.</summary>
    public List<TunnelEntry> Tunnels
    {
        get => _tunnels;
        set => _tunnels = value ?? new();
    }

    public ConnProtocol Protocol { get; set; } = ConnProtocol.Ssh;

    /// <summary>Color mark on the tab and in the list (e.g. red = production). Hex like "#E53935"; null = none.</summary>
    public string? TabColor { get; set; }

    /// <summary>What kind of machine it is (SessionIcons key, e.g. "hypervisor"); null = the default look.</summary>
    public string? Icon { get; set; }

    /// <summary>Shown in the "Favorites" group at the top of the list.</summary>
    public bool Favorite { get; set; }

    /// <summary>When a tab was last opened for this session ("Recent" group).</summary>
    public DateTime? LastUsed { get; set; }

    // Proxy for the connection from this PC (to the first jump host, or to the server when there is none).
    public ProxyKind ProxyType { get; set; } = ProxyKind.None;
    public string ProxyHost { get; set; } = "";
    public int ProxyPort { get; set; } = 8080;
    public string ProxyUser { get; set; } = "";
    /// <summary>Proxy password, DPAPI protected. Null = none.</summary>
    public string? ProtectedProxyPassword { get; set; }

    // Serial console settings (Protocol = Serial). 115200 8N1 = MikroTik default; most Cisco devices use 9600.
    public string ComPort { get; set; } = "";
    public int BaudRate { get; set; } = 115200;
    public int DataBits { get; set; } = 8;
    public Parity Parity { get; set; } = Parity.None;
    public StopBits StopBits { get; set; } = StopBits.One;
    public Handshake Handshake { get; set; } = Handshake.None;

    [JsonIgnore] public bool IsSerial => Protocol == ConnProtocol.Serial;
    [JsonIgnore] public bool IsVnc => Protocol == ConnProtocol.Vnc;

    /// <summary>VNC: only watch, no mouse or keyboard (can be switched in the tab).</summary>
    public bool VncViewOnly { get; set; }
    /// <summary>
    /// VNC: a saved SSH session that belongs to this desktop – for the file panel, and (VncTunnel) to carry
    /// the VNC connection itself. Null = none.
    /// </summary>
    public Guid? VncViaSessionId { get; set; }
    /// <summary>VNC goes through the SSH session above; Host / Port are then as seen from that server (e.g. localhost:5900).</summary>
    public bool VncTunnel { get; set; } = true;
    /// <summary>VNC picture: 0 = LAN, 1 = balanced, 2 = slow link, 3 = custom (VncJpeg / VncCompression).</summary>
    public int VncQuality { get; set; } = 1;
    /// <summary>JPEG quality 0–9 (custom).</summary>
    public int VncJpeg { get; set; } = 6;
    /// <summary>Compression level 0–9 (custom).</summary>
    public int VncCompression { get; set; } = 2;
    /// <summary>Ask the server to set its resolution to the size of the tab (if it can).</summary>
    public bool VncResizeRemote { get; set; }
    /// <summary>No clipboard in either direction.</summary>
    public bool VncNoClipboard { get; set; }
    /// <summary>Shared session: other viewers already connected stay connected.</summary>
    public bool VncShared { get; set; } = true;
    /// <summary>Where files dropped on the VNC picture go (remote path, e.g. "/C:/Users/x/Desktop"); asked once if not clear.</summary>
    public string? VncDropFolder { get; set; }
    /// <summary>The user was told (and agreed) that this connection without SSH is not encrypted.</summary>
    public bool VncPlainOk { get; set; }

    /// <summary>(JPEG quality, compression) for the chosen picture setting.</summary>
    [JsonIgnore] public (int Jpeg, int Compression) VncLevels => VncQuality switch
    {
        0 => (8, 1),
        2 => (3, 8),
        3 => (Math.Clamp(VncJpeg, 0, 9), Math.Clamp(VncCompression, 0, 9)),
        _ => (6, 2)
    };

    /// <summary>"user@host:22" or "COM3 · 115200".</summary>
    [JsonIgnore] public string Address => IsSerial
        ? $"{ComPort} · {BaudRate}"
        : IsVnc ? $"VNC {Host}:{Port}"
        : $"{(User.Length > 0 ? User + "@" : "")}{Host}:{Port}";

    /// <summary>Write the terminal output to a log file (Documents\\HortonSSH\\Logs by default).</summary>
    public bool LogToFile { get; set; }

    /// <summary>Typed into the shell right after login (e.g. "sudo -i"). Several lines = several commands.</summary>
    public string? StartupCommand { get; set; }

    /// <summary>Reconnect by itself when the connection drops (not after a normal logout).</summary>
    public bool AutoReconnect { get; set; } = true;

    /// <summary>No key file: try the keys of the SSH agent (OpenSSH agent / Pageant) before the password.</summary>
    public bool UseAgent { get; set; } = true;

    /// <summary>The AI assistant may not be used in tabs of this connection (e.g. sensitive servers).</summary>
    public bool AiDisabled { get; set; }

    /// <summary>
    /// Old device (switch, router, old server): also allow the weakest SSH algorithms
    /// (diffie-hellman-group1-sha1, 3des-cbc). Off: those are not offered.
    /// </summary>
    public bool LegacyAlgorithms { get; set; }

    /// <summary>Several lines pasted at once go in without asking (set from the question's tick box).</summary>
    public bool NoPasteWarning { get; set; }

    /// <summary>Keepalive interval in seconds, 0 = off.</summary>
    public int KeepAliveSeconds { get; set; } = 30;

    public SessionEntry Clone()
    {
        var c = (SessionEntry)MemberwiseClone();
        c._tunnels = _tunnels.Select(t => t.Clone()).ToList(); // editing the copy must not change the original
        return c;
    }
}

/// <summary>
/// One local port forward: 127.0.0.1:LocalPort on this PC -> RemoteHost:RemotePort as seen from the server.
/// RemoteHost "localhost" = the SSH server itself.
/// </summary>
public sealed class TunnelEntry
{
    public string? Name { get; set; }
    public TunnelKind Kind { get; set; } = TunnelKind.Local;
    public int LocalPort { get; set; }
    public string RemoteHost { get; set; } = "localhost";
    public int RemotePort { get; set; }

    public bool IsValid => LocalPort is > 0 and <= 65535 &&
                           (Kind == TunnelKind.Dynamic || (RemotePort is > 0 and <= 65535 && !string.IsNullOrWhiteSpace(RemoteHost)));

    public TunnelEntry Clone() => (TunnelEntry)MemberwiseClone();

    public override string ToString() =>
        Kind switch
        {
            TunnelKind.Dynamic => $"localhost:{LocalPort} (SOCKS proxy)",
            TunnelKind.Remote => $"server:{LocalPort} → {RemoteHost}:{RemotePort} (-R)",
            _ => $"localhost:{LocalPort} → {RemoteHost}:{RemotePort}"
        }
        + (string.IsNullOrWhiteSpace(Name) ? "" : $" ({Name})");
}

public enum TunnelKind
{
    /// <summary>ssh -L: one fixed target.</summary>
    Local = 0,
    /// <summary>ssh -D: SOCKS proxy, the client (browser, VNC viewer) chooses the target.</summary>
    Dynamic = 1,
    /// <summary>ssh -R: the server listens on LocalPort (on its own localhost) and forwards to RemoteHost:RemotePort as seen from this PC.</summary>
    Remote = 2
}

public enum ProxyKind
{
    None = 0,
    Http = 1,
    Socks4 = 2,
    Socks5 = 3
}

/// <summary>A pinned command shown in the right-hand panel.</summary>
public sealed class CommandEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Group { get; set; } = "";
    public string Title { get; set; } = "";
    public string Command { get; set; } = "";
    public string? Description { get; set; }

    List<string> _showForGroups = new();
    List<Guid> _showForSessions = new();

    /// <summary>Session folders this command is meant for. Empty (and no sessions either) = everywhere.</summary>
    public List<string> ShowForGroups { get => _showForGroups; set => _showForGroups = value ?? new(); }

    /// <summary>Single sessions this command is meant for.</summary>
    public List<Guid> ShowForSessions { get => _showForSessions; set => _showForSessions = value ?? new(); }

    [JsonIgnore] public bool IsScoped => _showForGroups.Count > 0 || _showForSessions.Count > 0;

    public bool AppliesTo(SessionEntry s) =>
        !IsScoped
        || _showForSessions.Contains(s.Id)
        || _showForGroups.Any(g => string.Equals(g, s.Group, StringComparison.CurrentCultureIgnoreCase));

    public CommandEntry Clone()
    {
        var c = (CommandEntry)MemberwiseClone();
        c._showForGroups = new List<string>(_showForGroups);
        c._showForSessions = new List<Guid>(_showForSessions);
        return c;
    }
}

/// <summary>A trusted server host key (like PuTTY's SshHostKeys / OpenSSH known_hosts).</summary>
public sealed class KnownHost
{
    public string HostPort { get; set; } = "";
    public string KeyType { get; set; } = "";
    public string FingerprintSha256 { get; set; } = "";
    public DateTime TrustedAt { get; set; } = DateTime.Now;
}

public sealed class AppSettings
{
    public string Language { get; set; } = "";
    public double WindowWidth { get; set; } = 1400;
    public double WindowHeight { get; set; } = 850;
    public bool WindowMaximized { get; set; }
    public double LeftPanelWidth { get; set; } = 230;
    public double RightPanelWidth { get; set; } = 300;
    public int FontSize { get; set; } = 14;
    /// <summary>Terminal font family (a monospace font installed on the PC).</summary>
    public string TerminalFont { get; set; } = "Cascadia Mono";
    /// <summary>Terminal color scheme id (TerminalSchemes), "auto" = follows light/dark mode.</summary>
    public string TerminalScheme { get; set; } = "auto";
    /// <summary>block | bar | underline</summary>
    public string CursorStyle { get; set; } = "block";
    public bool CursorBlink { get; set; } = true;
    /// <summary>"System", "Dark" or "Light".</summary>
    public string Theme { get; set; } = "System";
    /// <summary>Arrangement of the main window (Views/Layouts); applied at the next start.</summary>
    public string Layout { get; set; } = "classic";
    /// <summary>The layout picker was shown once (first start, or the first start after the update that added it).</summary>
    public bool LayoutAsked { get; set; }
    /// <summary>
    /// Try the SSH agent's keys and ~/.ssh/id_* when a session has no key file. Off by default: the keys'
    /// public halves would go to every server (it can recognize them, e.g. as a GitHub account's).
    /// </summary>
    public bool AutoKeys { get; set; }
    /// <summary>The file panel (SFTP) reads its folder again every few seconds while it is shown.</summary>
    public bool SftpAutoRefresh { get; set; } = true;
    /// <summary>VNC tabs write a step-by-step log (vnc-debug.log), for finding connection problems. Off by default.</summary>
    public bool VncDebugLog { get; set; }
    /// <summary>Keyboard shortcuts changed by the user: command id -> "Ctrl+Shift+S" ("" = none). See Keymap.</summary>
    public Dictionary<string, string> KeyBindings { get; set; } = new();
    /// <summary>Session folders (and the Favorites / Recent groups) the user closed in the side panel.</summary>
    public List<string> CollapsedGroups { get; set; } = new();
    /// <summary>The user's order of the session folders (drag and drop); folders not in it come after, by name.</summary>
    public List<string> SessionGroupOrder { get; set; } = new();
    /// <summary>The session list was put in name order once (0.5.1): from then on the saved order is the user's.</summary>
    public bool SessionOrderCustom { get; set; }
    /// <summary>Pinned command folders the user closed.</summary>
    public List<string> CollapsedCommandGroups { get; set; } = new();
    /// <summary>AI assistant (off by default). See Services.Ai.</summary>
    public AiSettings Ai { get; set; } = new();
    /// <summary>Folder of the session logs. Empty = Documents\\HortonSSH\\Logs.</summary>
    public string LogFolder { get; set; } = "";
    /// <summary>Command panel shows only the commands meant for the active tab's session.</summary>
    public bool CommandsOnlyActive { get; set; } = true;
    /// <summary>Ask before pasting several lines (they run at once in most shells). Off: only per-tab warnings stay
    /// (broadcast to several tabs, hidden control characters).</summary>
    public bool PasteWarnMultiLine { get; set; } = true;
    /// <summary>Last quick-connect addresses, newest first.</summary>
    public List<string> QuickHistory { get; set; } = new();

    // Automatic backups
    public bool BackupEnabled { get; set; } = true;
    /// <summary>change | hour | day | week (at most one backup per period; "change" = after each change, merged over 1 minute)</summary>
    public string BackupInterval { get; set; } = "change";
    public int BackupKeep { get; set; } = 7;
    /// <summary>Empty = data folder\Backups.</summary>
    public string BackupFolder { get; set; } = "";
    public bool BackupFolderAsked { get; set; }
    /// <summary>First start: existing ssh config / PuTTY sessions were offered for import (once).</summary>
    public bool ImportOfferAsked { get; set; }
    public DateTime? LastBackupAt { get; set; }
    public bool BackupPending { get; set; }
    public string? BackupLastHash { get; set; }

    /// <summary>Look for a new version on GitHub at start (at most once a day).</summary>
    public bool UpdateCheck { get; set; } = true;
    /// <summary>The user was asked once whether the program may contact GitHub for updates.</summary>
    public bool UpdateCheckAsked { get; set; }
    public DateTime? LastUpdateCheck { get; set; }
    /// <summary>Version the user chose to skip ("0.2.1"); not offered again.</summary>
    public string? SkippedVersion { get; set; }
}
