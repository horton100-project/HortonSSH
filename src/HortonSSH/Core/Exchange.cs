using System.IO;
using HortonSSH.Models;

namespace HortonSSH.Services;

/// <summary>Contents of an export file. Readable JSON, safe to share: there is no field for passwords at all.</summary>
public sealed class ExportFile
{
    public string Format { get; set; } = "HortonSSH";
    public int Version { get; set; } = 1;
    public DateTime Exported { get; set; } = DateTime.Now;
    public List<ExportSession>? Sessions { get; set; }
    public List<ExportCommand>? Commands { get; set; }
    /// <summary>Present only if saved passwords were exported (encrypted with the export password).</summary>
    public ExportSecretsInfo? Secrets { get; set; }
}

public sealed class ExportSecretsInfo
{
    public string Kdf { get; set; } = "PBKDF2-SHA256";
    public int Iterations { get; set; } = SecretBox.DefaultIterations;
    public string Salt { get; set; } = "";
    public string Cipher { get; set; } = "AES-256-GCM";
    /// <summary>A known text encrypted with the key: tells a wrong password apart.</summary>
    public string Check { get; set; } = "";
}

public sealed class ExportSession
{
    public string? Name { get; set; }
    public string? Group { get; set; }
    public string? Host { get; set; }
    public int Port { get; set; } = 22;
    public string? User { get; set; }
    public AuthKind Auth { get; set; }
    public string? KeyPath { get; set; }
    public string? Notes { get; set; }
    /// <summary>Name of the jump host session (ids are not exported).</summary>
    public string? Jump { get; set; }
    public List<TunnelEntry>? Tunnels { get; set; }
    // Saved passwords, only with an export password (SecretBox format)
    public string? EncPassword { get; set; }
    public string? EncKeyPassphrase { get; set; }
    public string? EncProxyPassword { get; set; }
    public string? StartupCommand { get; set; }
    public bool? LogToFile { get; set; }        // only written when true
    public bool? AutoReconnect { get; set; }    // only written when false
    public bool? UseAgent { get; set; }         // only written when false
    public bool? AiDisabled { get; set; }       // only written when true
    public bool? LegacyAlgorithms { get; set; } // only written when true
    public bool? NoPasteWarning { get; set; }   // only written when true
    public bool? VncViewOnly { get; set; }      // VNC: only written when true
    /// <summary>VNC through this SSH session (by name, like Jump).</summary>
    public string? VncVia { get; set; }
    public bool? VncTunnel { get; set; }
    public int? VncQuality { get; set; }
    public int? VncJpeg { get; set; }
    public int? VncCompression { get; set; }
    public bool? VncResizeRemote { get; set; }
    public bool? VncNoClipboard { get; set; }
    public bool? VncShared { get; set; }
    public int? KeepAliveSeconds { get; set; }  // only written when not 30

    public string? TabColor { get; set; }
    public string? Icon { get; set; }
    public bool? Favorite { get; set; }   // only written when true

    // Proxy (password never exported)
    public ProxyKind? ProxyType { get; set; }
    public string? ProxyHost { get; set; }
    public int? ProxyPort { get; set; }
    public string? ProxyUser { get; set; }

    // Serial console (only written for serial sessions)
    public ConnProtocol? Protocol { get; set; }
    public string? ComPort { get; set; }
    public int? BaudRate { get; set; }
    public int? DataBits { get; set; }
    public System.IO.Ports.Parity? Parity { get; set; }
    public System.IO.Ports.StopBits? StopBits { get; set; }
    public System.IO.Ports.Handshake? Handshake { get; set; }
}

public sealed class ExportCommand
{
    public string? Group { get; set; }
    public string? Title { get; set; }
    public string? Command { get; set; }
    public string? Description { get; set; }
    /// <summary>Session folders the command is meant for.</summary>
    public List<string>? ShowForGroups { get; set; }
    /// <summary>Sessions the command is meant for, by name (ids are not exported).</summary>
    public List<string>? ShowForSessions { get; set; }
}

/// <summary>Export / import of saved sessions and pinned commands.</summary>
public static class Exchange
{
    public const int CurrentVersion = 1;

    /// <param name="secretsPassword">If set (and sessions are exported), saved passwords go into the file, encrypted with it.</param>
    public static (int Sessions, int Commands, int Secrets) Export(string path, bool sessions, bool commands, string? secretsPassword = null)
    {
        var f = new ExportFile
        {
            Version = CurrentVersion,
            Sessions = sessions ? AppData.Sessions.Select(ToExport).ToList() : null,
            Commands = commands ? AppData.Commands.Select(ToExport).ToList() : null
        };

        int secrets = 0;
        if (sessions && !string.IsNullOrEmpty(secretsPassword))
        {
            var salt = SecretBox.NewSalt();
            var key = SecretBox.DeriveKey(secretsPassword, salt, SecretBox.DefaultIterations);
            try
            {
                f.Secrets = new ExportSecretsInfo
                {
                    Iterations = SecretBox.DefaultIterations,
                    Salt = Convert.ToBase64String(salt),
                    Check = SecretBox.Encrypt(key, SecretBox.CheckText)
                };
                string? Enc(string? dpapi)
                {
                    var plain = Secrets.Unprotect(dpapi);
                    if (plain == null) return null;
                    secrets++;
                    return SecretBox.Encrypt(key, plain);
                }
                for (int i = 0; i < AppData.Sessions.Count; i++)
                {
                    var src = AppData.Sessions[i];
                    var dst = f.Sessions![i];
                    dst.EncPassword = Enc(src.ProtectedPassword);
                    dst.EncKeyPassphrase = Enc(src.ProtectedKeyPassphrase);
                    dst.EncProxyPassword = Enc(src.ProtectedProxyPassword);
                }
            }
            finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(key); }
        }

        Storage.WriteJson(path, f);
        return (f.Sessions?.Count ?? 0, f.Commands?.Count ?? 0, secrets);
    }

    /// <summary>True if any session in the store has a saved password, passphrase or proxy password.</summary>
    public static bool HasSavedSecrets() =>
        AppData.Sessions.Any(s => s.ProtectedPassword != null || s.ProtectedKeyPassphrase != null || s.ProtectedProxyPassword != null);

    /// <summary>
    /// Decrypts the passwords of the file with the export password and saves them with DPAPI (this user, this PC).
    /// Returns how many were restored, or null if the password is wrong.
    /// </summary>
    public static int? UnlockSecrets(Preview p, string password)
    {
        var info = p.SecretsInfo;
        if (info == null || p.Encrypted.Count == 0) return 0;
        if (info.Iterations is < 10_000 or > 10_000_000) return null;
        byte[] salt;
        try { salt = Convert.FromBase64String(info.Salt); } catch { return null; }
        var key = SecretBox.DeriveKey(password, salt, info.Iterations);
        try
        {
            if (SecretBox.Decrypt(key, info.Check) != SecretBox.CheckText) return null;
            int n = 0;
            foreach (var (s, enc) in p.Encrypted)
            {
                if (SecretBox.Decrypt(key, enc.Password) is { } pw) { s.ProtectedPassword = Secrets.Protect(pw); n++; }
                if (SecretBox.Decrypt(key, enc.KeyPassphrase) is { } kp) { s.ProtectedKeyPassphrase = Secrets.Protect(kp); n++; }
                if (SecretBox.Decrypt(key, enc.ProxyPassword) is { } xp) { s.ProtectedProxyPassword = Secrets.Protect(xp); n++; }
            }
            return n;
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(key); }
    }

    /// <summary>What an import would add. Nothing is changed until the caller applies it.</summary>
    public sealed class Preview
    {
        public List<SessionEntry> NewSessions { get; } = new();
        public int DupSessions { get; set; }
        public List<CommandEntry> NewCommands { get; } = new();
        public int DupCommands { get; set; }
        /// <summary>Encrypted passwords of the new sessions (only if the file has them).</summary>
        public ExportSecretsInfo? SecretsInfo { get; set; }
        public Dictionary<SessionEntry, (string? Password, string? KeyPassphrase, string? ProxyPassword)> Encrypted { get; } = new();
        public int EncryptedCount => Encrypted.Values.Sum(e => (e.Password != null ? 1 : 0) + (e.KeyPassphrase != null ? 1 : 0) + (e.ProxyPassword != null ? 1 : 0));
    }

    public static Preview Read(string path)
    {
        var f = Storage.ReadJson<ExportFile>(path) ?? throw new InvalidDataException("empty file");
        if (f.Format is not ("HortonSSH" or "SshDeck")) throw new InvalidDataException("not a Horton SSH export"); // SshDeck = files made before the rename
        if (f.Version > CurrentVersion) throw new InvalidDataException($"made by a newer Horton SSH (format {f.Version})");

        var p = new Preview { SecretsInfo = f.Secrets };
        var jumpNames = new List<(SessionEntry Session, string Jump)>();
        var viaNames = new List<(SessionEntry Session, string Via)>();

        foreach (var s in f.Sessions ?? new())
        {
            if (s == null) continue;
            bool serial = s.Protocol == ConnProtocol.Serial;
            if (serial ? string.IsNullOrWhiteSpace(s.ComPort) : string.IsNullOrWhiteSpace(s.Host)) continue;
            var host = s.Host?.Trim() ?? "";
            var c = new SessionEntry
            {
                Host = host,
                Name = string.IsNullOrWhiteSpace(s.Name) ? (serial ? s.ComPort!.Trim() : host) : s.Name.Trim(),
                Protocol = serial ? ConnProtocol.Serial : s.Protocol == ConnProtocol.Vnc ? ConnProtocol.Vnc : ConnProtocol.Ssh,
                VncViewOnly = s.VncViewOnly ?? false,
                VncTunnel = s.VncTunnel ?? true,
                VncQuality = s.VncQuality is >= 0 and <= 3 ? s.VncQuality.Value : 1,
                VncJpeg = s.VncJpeg is >= 0 and <= 9 ? s.VncJpeg.Value : 6,
                VncCompression = s.VncCompression is >= 0 and <= 9 ? s.VncCompression.Value : 2,
                VncResizeRemote = s.VncResizeRemote ?? false,
                VncNoClipboard = s.VncNoClipboard ?? false,
                VncShared = s.VncShared ?? true,
                TabColor = string.IsNullOrWhiteSpace(s.TabColor) ? null : s.TabColor.Trim(),
                Icon = SessionIcons.Shape(s.Icon) != null ? s.Icon : null,
                Favorite = s.Favorite ?? false,
                ProxyType = s.ProxyType ?? ProxyKind.None,
                ProxyHost = s.ProxyHost?.Trim() ?? "",
                ProxyPort = s.ProxyPort is > 0 and <= 65535 ? s.ProxyPort.Value : 8080,
                ProxyUser = s.ProxyUser?.Trim() ?? "",
                ComPort = serial ? s.ComPort!.Trim().ToUpperInvariant() : "",
                BaudRate = s.BaudRate is > 0 ? s.BaudRate.Value : 115200,
                DataBits = s.DataBits is >= 5 and <= 8 ? s.DataBits.Value : 8,
                Parity = s.Parity ?? System.IO.Ports.Parity.None,
                StopBits = s.StopBits is { } sb && sb != System.IO.Ports.StopBits.None ? sb : System.IO.Ports.StopBits.One,
                Handshake = s.Handshake ?? System.IO.Ports.Handshake.None,
                Group = s.Group?.Trim() ?? "",
                User = s.User?.Trim() ?? "",
                Port = s.Port is > 0 and <= 65535 ? s.Port : s.Protocol == ConnProtocol.Vnc ? 5900 : 22,
                Auth = s.Auth,
                KeyPath = string.IsNullOrWhiteSpace(s.KeyPath) ? null : s.KeyPath.Trim(),
                Notes = string.IsNullOrWhiteSpace(s.Notes) ? null : s.Notes,
                Tunnels = s.Tunnels?.Where(t => t != null && t.IsValid).Select(t => t.Clone()).ToList() ?? new(),
                StartupCommand = string.IsNullOrWhiteSpace(s.StartupCommand) ? null : s.StartupCommand,
                LogToFile = s.LogToFile ?? false,
                AutoReconnect = s.AutoReconnect ?? true,
                UseAgent = s.UseAgent ?? true,
                AiDisabled = s.AiDisabled ?? false,
                LegacyAlgorithms = s.LegacyAlgorithms ?? false,
                NoPasteWarning = s.NoPasteWarning ?? false,
                KeepAliveSeconds = s.KeepAliveSeconds is >= 0 and <= 3600 ? s.KeepAliveSeconds.Value : 30
            };

            if (AppData.Sessions.Concat(p.NewSessions).Any(o => SameSession(o, c))) p.DupSessions++;
            else
            {
                p.NewSessions.Add(c);
                if (f.Secrets != null && (s.EncPassword ?? s.EncKeyPassphrase ?? s.EncProxyPassword) != null)
                    p.Encrypted[c] = (s.EncPassword, s.EncKeyPassphrase, s.EncProxyPassword);
                if (!string.IsNullOrWhiteSpace(s.Jump)) jumpNames.Add((c, s.Jump.Trim()));
                if (!string.IsNullOrWhiteSpace(s.VncVia)) viaNames.Add((c, s.VncVia.Trim()));
            }
        }
        foreach (var (c, via) in viaNames)
        {
            var v = p.NewSessions.FirstOrDefault(x => x != c && !x.IsVnc && !x.IsSerial && x.Name.Equals(via, StringComparison.CurrentCultureIgnoreCase))
                 ?? AppData.Sessions.FirstOrDefault(x => !x.IsVnc && !x.IsSerial && x.Name.Equals(via, StringComparison.CurrentCultureIgnoreCase));
            c.VncViaSessionId = v?.Id;
        }

        // Jump hosts are referenced by name: look in the file first, then in what is already saved.
        foreach (var (c, jump) in jumpNames)
        {
            var j = p.NewSessions.FirstOrDefault(x => x != c && x.Name.Equals(jump, StringComparison.CurrentCultureIgnoreCase))
                 ?? AppData.Sessions.FirstOrDefault(x => x.Name.Equals(jump, StringComparison.CurrentCultureIgnoreCase));
            c.JumpSessionId = j?.Id;
        }

        foreach (var cmd in f.Commands ?? new())
        {
            if (cmd == null || string.IsNullOrWhiteSpace(cmd.Command)) continue;
            var c = new CommandEntry
            {
                Command = cmd.Command,
                Group = cmd.Group?.Trim() ?? "",
                Title = string.IsNullOrWhiteSpace(cmd.Title) ? cmd.Command.Trim() : cmd.Title.Trim(),
                Description = string.IsNullOrWhiteSpace(cmd.Description) ? null : cmd.Description,
                ShowForGroups = cmd.ShowForGroups?.Where(g => !string.IsNullOrWhiteSpace(g)).Select(g => g.Trim()).ToList() ?? new(),
                // Sessions by name: from the same file first, then from what is already saved.
                ShowForSessions = (cmd.ShowForSessions ?? new())
                    .Select(n => p.NewSessions.FirstOrDefault(x => x.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase))
                              ?? AppData.Sessions.FirstOrDefault(x => x.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase)))
                    .OfType<SessionEntry>().Select(x => x.Id).Distinct().ToList()
            };

            if (AppData.Commands.Concat(p.NewCommands).Any(o => SameCommand(o, c))) p.DupCommands++;
            else p.NewCommands.Add(c);
        }

        return p;
    }

    static string? NullIfEmpty(string? v) => string.IsNullOrWhiteSpace(v) ? null : v;

    // Passwords are not copied: the export format has no field for them.
    static ExportSession ToExport(SessionEntry s) => new()
    {
        Name = s.Name,
        Group = NullIfEmpty(s.Group),
        Host = s.Host,
        Port = s.Port,
        User = NullIfEmpty(s.User),
        Auth = s.Auth,
        KeyPath = s.Auth == AuthKind.PrivateKey ? NullIfEmpty(s.KeyPath) : null,
        Notes = NullIfEmpty(s.Notes),
        Jump = s.JumpSessionId is Guid j ? AppData.Sessions.FirstOrDefault(x => x.Id == j)?.Name : null,
        Tunnels = s.Tunnels.Count > 0 ? s.Tunnels.Select(t => t.Clone()).ToList() : null,
        StartupCommand = NullIfEmpty(s.StartupCommand),
        LogToFile = s.LogToFile ? true : null,
        AutoReconnect = s.AutoReconnect ? null : false,
        UseAgent = s.UseAgent ? null : false,
        AiDisabled = s.AiDisabled ? true : null,
        LegacyAlgorithms = s.LegacyAlgorithms ? true : null,
        NoPasteWarning = s.NoPasteWarning ? true : null,
        KeepAliveSeconds = s.KeepAliveSeconds == 30 || s.IsSerial ? null : s.KeepAliveSeconds,
        TabColor = NullIfEmpty(s.TabColor),
        Icon = NullIfEmpty(s.Icon),
        Favorite = s.Favorite ? true : null,
        ProxyType = s.ProxyType != ProxyKind.None ? s.ProxyType : null,
        ProxyHost = s.ProxyType != ProxyKind.None ? s.ProxyHost : null,
        ProxyPort = s.ProxyType != ProxyKind.None ? s.ProxyPort : null,
        ProxyUser = s.ProxyType != ProxyKind.None ? NullIfEmpty(s.ProxyUser) : null,
        Protocol = s.IsSerial ? ConnProtocol.Serial : s.IsVnc ? ConnProtocol.Vnc : null,
        VncViewOnly = s.IsVnc && s.VncViewOnly ? true : null,
        VncTunnel = s.IsVnc && s.VncViaSessionId != null ? s.VncTunnel : null,
        VncQuality = s.IsVnc ? s.VncQuality : null,
        VncJpeg = s.IsVnc && s.VncQuality == 3 ? s.VncJpeg : null,
        VncCompression = s.IsVnc && s.VncQuality == 3 ? s.VncCompression : null,
        VncResizeRemote = s.IsVnc && s.VncResizeRemote ? true : null,
        VncNoClipboard = s.IsVnc && s.VncNoClipboard ? true : null,
        VncShared = s.IsVnc && !s.VncShared ? false : null,
        VncVia = s.IsVnc && s.VncViaSessionId is Guid vv ? AppData.Sessions.FirstOrDefault(x => x.Id == vv)?.Name : null,
        ComPort = s.IsSerial ? s.ComPort : null,
        BaudRate = s.IsSerial ? s.BaudRate : null,
        DataBits = s.IsSerial ? s.DataBits : null,
        Parity = s.IsSerial ? s.Parity : null,
        StopBits = s.IsSerial ? s.StopBits : null,
        Handshake = s.IsSerial ? s.Handshake : null
    };

    static ExportCommand ToExport(CommandEntry c) => new()
    {
        Group = NullIfEmpty(c.Group),
        Title = c.Title,
        Command = c.Command,
        Description = NullIfEmpty(c.Description),
        ShowForGroups = c.ShowForGroups.Count > 0 ? c.ShowForGroups.ToList() : null,
        ShowForSessions = c.ShowForSessions.Count > 0
            ? c.ShowForSessions.Select(id => AppData.Sessions.FirstOrDefault(s => s.Id == id)?.Name).OfType<string>().ToList()
            : null
    };

    static bool SameSession(SessionEntry a, SessionEntry b) =>
        string.Equals(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase) &&
        string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase) &&
        a.Port == b.Port &&
        string.Equals(a.User, b.User, StringComparison.Ordinal);

    static bool SameCommand(CommandEntry a, CommandEntry b) =>
        string.Equals(a.Group, b.Group, StringComparison.CurrentCultureIgnoreCase) &&
        string.Equals(a.Command.Trim(), b.Command.Trim(), StringComparison.Ordinal);
}
