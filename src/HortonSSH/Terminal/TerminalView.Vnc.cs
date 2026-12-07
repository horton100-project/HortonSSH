using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using HortonSSH.Models;
using HortonSSH.Services;
using HortonSSH.Views;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace HortonSSH.Terminal;

/// <summary>
/// A VNC tab: the same tab (state, reconnect, close) as a terminal, but the web view shows noVNC
/// (Web/vnc.html), served by a VncBridge that connects it to the VNC server.
/// </summary>
public sealed partial class TerminalView
{
    VncBridge? _vnc;
    bool _vncWasConnected;
    bool _vncAskPassword;   // the saved password was refused: ask next time
    string? _vncPassword;   // typed this session (memory only, for reconnect)
    SshRoute? _vncRoute;    // the SSH connection that carries the VNC tunnel

    /// <summary>The SSH session that belongs to a VNC tab (tunnel, file panel), or null. Terminal tabs: null.</summary>
    SessionEntry? SshTarget => Session.IsVnc && Session.VncViaSessionId is Guid id
        ? AppData.Sessions.FirstOrDefault(x => x.Id == id && !x.IsVnc && !x.IsSerial) : null;

    bool VncTunnel => Session.VncTunnel && SshTarget != null;

    /// <summary>The address shown and used for the server's key: through a tunnel "ssh-host>host".</summary>
    string VncKeyHost => VncTunnel ? $"{SshTarget!.Host.Trim()}>{Session.Host.Trim()}" : Session.Host.Trim();

    void VncDropTunnel()
    {
        try { _vncRoute?.Dispose(); } catch { }
        _vncRoute = null;
    }

    /// <summary>
    /// Logs in data for the VNC tab's SSH session (jump hosts too), asked like for a terminal; kept for
    /// reconnect and the file panel. False when cancelled or the session is missing.
    /// </summary>
    async Task<bool> EnsureSshCredsAsync()
    {
        if (_creds != null) return true;
        var ssh = SshTarget;
        if (ssh == null) return false;
        var chain = BuildJumpChain(ssh, out var err);
        if (chain == null) { await Dialogs.Message(Session.Name, err ?? "", Owner); return false; }
        var jumps = new List<JumpHop>();
        foreach (var js in chain)
        {
            var c = await PrepareHop(js);
            if (c == null) return false;
            jumps.Add(new JumpHop(js, c.Value.User, c.Value.Password, c.Value.Key));
        }
        var t = await PrepareHop(ssh);
        if (t == null) return false;
        _creds = (jumps, t.Value.User, t.Value.Password, t.Value.Key);
        return true;
    }

    async Task OpenVncFilesAsync()
    {
        if (await EnsureSshCredsAsync() && !_disposed) ToggleFiles();
    }

    static bool IsLoopbackHost(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || (System.Net.IPAddress.TryParse(host.Trim('[', ']'), out var ip) && System.Net.IPAddress.IsLoopback(ip));

    /// <summary>No SSH connection set: the file panel uses the VNC server's own file transfer.</summary>
    bool VncFilesDirect => Session.IsVnc && SshTarget == null;

    /// <summary>The VNC password for the file transfer connection (background thread): the one in use, the saved one, or asked.</summary>
    string? VncFtPassword()
    {
        var pw = _vncAskPassword ? null : _vncPassword ?? Secrets.Unprotect(Session.ProtectedPassword);
        if (!string.IsNullOrEmpty(pw)) return pw;
        var owner = Dialogs.MainWindow;
        var label = Loc.T("Vnc_Password", Session.Host + ":" + Session.Port);
        pw = Dialogs.OnUi(() => Dialogs.Prompt(Session.Name, label, secret: true, owner: owner));
        if (pw != null) _vncPassword = pw;
        return pw;
    }

    // ---------- files dropped on the picture ----------

    readonly Dictionary<string, TaskCompletionSource<byte[]>> _chunkWaits = new();

    /// <summary>
    /// The page lists what was dropped (relative paths, sizes); the files themselves are read from the
    /// page piece by piece while uploading. They go to the remote desktop through the file panel
    /// (which opens, shows the progress and can cancel).
    /// </summary>
    async Task HandleDropAsync(JsonElement m)
    {
        try
        {
            var dirs = new List<string>();
            var files = new List<(string Rel, long Size, Func<Stream> Open)>();
            if (m.TryGetProperty("dirs", out var d) && d.ValueKind == JsonValueKind.Array)
                foreach (var x in d.EnumerateArray())
                    if (SafeRel(x.ValueKind == JsonValueKind.String ? x.GetString() : null) is { } r) dirs.Add(r);
            if (m.TryGetProperty("files", out var f) && f.ValueKind == JsonValueKind.Array)
                foreach (var x in f.EnumerateArray())
                {
                    if (SafeRel(Str(x, "rel")) is not { } rel) continue;
                    if (!x.TryGetProperty("id", out var xi) || !xi.TryGetInt32(out var id)) continue;
                    if (!x.TryGetProperty("size", out var xs) || !xs.TryGetInt64(out var size) || size < 0) continue;
                    files.Add((rel, size, () => new PageFileStream(FetchDropChunk, id, size)));
                }
            if (files.Count + dirs.Count == 0) return;
            VncLog.Write($"drop: {files.Count} files, {dirs.Count} folders");

            if (SshTarget != null && !await EnsureSshCredsAsync()) return;
            if (_disposed) return;
            if (!FilesVisible) ToggleFiles();
            var panel = _files;
            if (panel == null || !await panel.ConnectAsync()) return;
            if (panel.Busy || panel.Fs is not { } fs)
            {
                await Dialogs.Message(Session.Name, Loc.T("VncFt_Busy"), Owner);
                return;
            }
            var folder = await DropFolderAsync(fs);
            if (folder == null) return;
            await panel.UploadDropped(folder, dirs, files);
        }
        finally
        {
            Post(new { t = "dropDone" }); // the page lets go of the files
        }
    }

    /// <summary>A relative path from the page, or null if it could leave the target folder.</summary>
    static string? SafeRel(string? rel)
    {
        if (string.IsNullOrEmpty(rel)) return null;
        var parts = rel.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(p => p is "." or ".." || p.Contains(':') || p.Any(char.IsControl))) return null;
        return string.Join("/", parts);
    }

    /// <summary>
    /// The remote desktop folder: the one chosen before (if it still exists), the only user's desktop,
    /// or asked (several users, or none found) and remembered for this connection.
    /// </summary>
    async Task<string?> DropFolderAsync(IRemoteFs fs)
    {
        List<string> found;
        try { found = await Task.Run(() => fs.DesktopFolders()); } catch { found = new(); }
        var saved = Session.VncDropFolder;
        if (!string.IsNullOrEmpty(saved)
            && (found.Contains(saved) || await Task.Run(() => { try { return fs.Exists(saved); } catch { return false; } })))
            return saved;
        if (found.Count == 1) return found[0];

        var text = found.Count > 1 ? Loc.T("VncFt_WhichDesktop", string.Join("\n", found)) : Loc.T("VncFt_NoDesktop");
        var r = await Dialogs.Prompt(Session.Name, text, initial: found.FirstOrDefault() ?? fs.Home, owner: Owner);
        if (string.IsNullOrWhiteSpace(r)) return null;
        var folder = r.Trim().Replace('\\', '/').TrimEnd('/');
        if (!folder.StartsWith('/')) folder = "/" + folder; // "C:/Users/x/Desktop" -> "/C:/Users/x/Desktop"
        SaveSecret(Session, x => x.VncDropFolder = folder);
        return folder;
    }

    /// <summary>One piece of a dropped file, asked from the page (background thread, waits at most a minute).</summary>
    byte[] FetchDropChunk(int id, long off, int len)
    {
        var key = id + ":" + off;
        var tcs = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_chunkWaits) _chunkWaits[key] = tcs;
        Dispatcher.UIThread.Post(() => Post(new { t = "readFile", id, off, len }));
        try { return tcs.Task.WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult(); }
        finally { lock (_chunkWaits) _chunkWaits.Remove(key); }
    }

    void OnDropChunk(JsonElement m)
    {
        long id = m.TryGetProperty("id", out var ci) && ci.TryGetInt64(out var cv) ? cv : -1;
        long off = m.TryGetProperty("off", out var co) && co.TryGetInt64(out var ov) ? ov : -1;
        TaskCompletionSource<byte[]>? wait;
        lock (_chunkWaits) _chunkWaits.TryGetValue(id + ":" + off, out wait);
        if (wait == null) return;
        var err = Str(m, "err");
        if (err.Length > 0) { wait.TrySetException(new IOException(err)); return; }
        try { wait.TrySetResult(Convert.FromBase64String(Str(m, "d"))); }
        catch (FormatException ex) { wait.TrySetException(ex); }
    }

    void LoadVncPage()
    {
        VncLog.Write($"--- VNC tab {Session.Host}:{Session.Port}, page html {App.VncHtml.Length} chars");
        _vnc ??= new VncBridge(App.VncHtml);
        VncLog.Write("bridge listening, navigate to " + _vnc.PageUrl.Replace(_vnc.PageUrl.Split('/')[3], "<token>"));
        _vnc.TargetError += err => Dispatcher.UIThread.Post(() =>
        {
            // While reconnecting by itself the server may still be down (restart): keep trying.
            // Not after a refused SSH login (_creds was cleared): that needs the user.
            if (State != TabState.Disconnected)
                Disconnected(Loc.T("Vnc_ConnectFailed", Session.Host, Session.Port, err), retry: _autoAttempt > 0 && (!VncTunnel || _creds != null));
        });
        _web.Navigate(new Uri(_vnc.PageUrl));
    }

    void VncLabels() => Post(new
    {
        t = "labels",
        cad = "Ctrl+Alt+Del", cadTip = Loc.T("Vnc_CadTip"),
        scale = Loc.T("Vnc_Scale"), scaleTip = Loc.T("Vnc_ScaleTip"),
        view = Loc.T("Vnc_ViewOnly"), viewTip = Loc.T("Vnc_ViewOnlyTip"),
        clip = Loc.T("Vnc_Clip"), clipTip = Loc.T("Vnc_ClipTip"),
        shot = Loc.T("Vnc_Shot"), shotTip = Loc.T("Vnc_ShotTip"),
        full = Loc.T("Vnc_Full"), fullTip = Loc.T("Vnc_FullTip"), fullExit = Loc.T("Vnc_FullExit"),
        again = Loc.T("Vnc_Reconnect"),
        connecting = Loc.T("Vnc_Connecting", Session.Host + ":" + Session.Port + (VncTunnel ? "  (SSH: " + SshTarget!.Name + ")" : "")),
        qLan = Loc.T("Vnc_QLan"), qBalanced = Loc.T("Vnc_QBalanced"), qSlow = Loc.T("Vnc_QSlow"), qCustom = Loc.T("Vnc_QCustom"),
        quality = Loc.T("Vnc_Quality"), qTip = Loc.T("Vnc_QualityTip"),
        resize = Loc.T("Vnc_ResizeShort"), resizeTip = Loc.T("Vnc_ResizeTip"),
        files = Loc.T("Vnc_Files"), filesTip = Loc.T(SshTarget != null ? "Vnc_FilesTip" : "Vnc_FilesTipVnc"),
        hasFiles = true, drop = Loc.T("VncFt_DropHere")
    });

    async Task ConnectVncAsync()
    {
        if (_vnc == null) { Disconnected("VNC"); return; }
        var host = Session.Host.Trim();
        var port = Session.Port;
        var ssh = SshTarget;
        if (VncTunnel)
        {
            // Through SSH: log in data first (dialogs here), the connection itself when the page asks for it
            if (!await EnsureSshCredsAsync()) { Disconnected(Loc.T("Conn_Cancelled")); return; }
            var creds = _creds!.Value;
            var owner = Dialogs.MainWindow;
            VncLog.Write($"ConnectVncAsync: through SSH '{ssh!.Name}' to {host}:{port}");
            _vnc.OpenTarget = async ct =>
            {
                VncDropTunnel();
                var route = new SshRoute
                {
                    VerifyHostKey = HostKeyVerifier.Verify,
                    AskPrompt = (hop, prompt, echo) => Dialogs.OnUi(() => Dialogs.Prompt(hop, prompt, secret: !echo, owner: owner)),
                    AskPassword = AskPasswordLater
                };
                route.Jumps.AddRange(creds.Jumps);
                route.KeepAlive = KeepAliveOf(ssh);
                _vncRoute = route;
                SshClient client;
                try
                {
                    client = await Task.Run(() => route.Connect(ssh, creds.User, creds.Password, creds.Key, info => new SshClient(info)), ct);
                }
                catch (SshAuthenticationException)
                {
                    var hop = route.CurrentHop ?? ssh;
                    _forcePasswordPrompt.Add(hop.Id); // a saved password may be outdated: ask next time
                    _creds = null;
                    throw new InvalidOperationException(HopPrefix(hop) + Loc.T("Conn_AuthFailed"));
                }
                VncLog.Write("bridge: SSH connected, opening the tunnel");
                var fwd = new ForwardedPortLocal("127.0.0.1", 0, host, (uint)port);
                client.AddForwardedPort(fwd);
                fwd.Start();
                var tc = new TcpClient { NoDelay = true };
                try { await tc.ConnectAsync("127.0.0.1", (int)fwd.BoundPort, ct); }
                catch { tc.Dispose(); throw; }
                return new NetworkStream(tc.Client, ownsSocket: true);
            };
            PostVncConnect();
            return;
        }

        // Without SSH the picture, every key typed (passwords on the remote computer too) and the files go
        // over the network unencrypted, and the VNC password can be guessed from a recorded login.
        // Said once per connection (not for this computer itself).
        if (!Session.VncPlainOk && !IsLoopbackHost(host))
        {
            if (!await Dialogs.Confirm(Session.Name, Loc.T("Vnc_PlainWarn", host), warning: true, owner: Owner))
            {
                Disconnected(Loc.T("Conn_Cancelled"));
                return;
            }
            SaveSecret(Session, x => x.VncPlainOk = true);
        }

        VncLog.Write("ConnectVncAsync: sending 'connect' to the page");
        _vnc.OpenTarget = async ct =>
        {
            VncLog.Write($"bridge: connecting TCP to {host}:{port}");
            var tc = new TcpClient { NoDelay = true };
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            try { await tc.ConnectAsync(host, port, timeout.Token); }
            catch (OperationCanceledException) { tc.Dispose(); throw new TimeoutException(Loc.T("Vnc_Timeout")); }
            catch { tc.Dispose(); throw; }
            VncLog.Write("bridge: TCP connected");
            return new NetworkStream(tc.Client, ownsSocket: true);
        };

        PostVncConnect();
        await Task.CompletedTask;
    }

    void PostVncConnect()
    {
        // The saved password (if any) goes along; noVNC uses it only if the server asks.
        var password = _vncAskPassword ? null : _vncPassword ?? Secrets.Unprotect(Session.ProtectedPassword);
        var (jpeg, compression) = Session.VncLevels;
        Post(new
        {
            t = "connect",
            url = _vnc!.WsUrl,
            user = Session.User,
            password = password ?? "",
            viewOnly = Session.VncViewOnly,
            shared = Session.VncShared,
            noClip = Session.VncNoClipboard,
            resize = Session.VncResizeRemote,
            preset = Session.VncQuality,
            jpeg,
            compression
        });
    }

    /// <summary>Messages of the VNC page. True when handled.</summary>
    bool OnVncMessage(string type, JsonElement m)
    {
        switch (type)
        {
            case "ready":
                if (_ready) { VncLabels(); return true; }
                _ready = true;
                VncLabels();
                _ = ConnectAsync();
                return true;

            case "connected":
                _vncWasConnected = true;
                _vncAskPassword = false;
                _autoAttempt = 0;
                SetState(TabState.Connected);
                return true;

            case "disconnected":
                if (State == TabState.Disconnected) return true; // already said why (failed / refused)
                var clean = m.TryGetProperty("clean", out var c) && c.ValueKind == JsonValueKind.True;
                var was = m.TryGetProperty("was", out var w) && w.ValueKind == JsonValueKind.True;
                var why = Str(m, "reason").Replace("Failed when connecting:", "").Trim();
                var info = was ? Loc.T(clean ? "Vnc_Closed" : "Vnc_Lost") : Loc.T("Vnc_NotConnected");
                if (why.Length > 0) info += "\n(" + why + ")";
                var secHint = !was ? SecurityHint(why) : null;
                if (secHint != null) info += "\n\n" + secHint;
                Disconnected(info, retry: (was && !clean) || (_autoAttempt > 0 && secHint == null));
                return true;

            case "creds":
                _ = AnswerVncCredentials(m);
                return true;

            case "secfail":
                _vncAskPassword = true; // wrong password: ask next time
                _vncPassword = null;
                var reason = Str(m, "reason");
                Disconnected(Loc.T("Vnc_AuthFailed") + (reason.Length > 0 ? " (" + reason + ")" : ""));
                return true;

            case "verify":
                _ = VerifyVncServer(Str(m, "type"), Str(m, "key"));
                return true;

            case "quality": // toolbar: another picture setting, remembered for this connection
                if (m.TryGetProperty("preset", out var qp) && qp.TryGetInt32(out var q) && q is >= 0 and <= 3)
                    SaveSecret(Session, x => x.VncQuality = q);
                return true;

            case "resize":
                SaveSecret(Session, x => x.VncResizeRemote = m.TryGetProperty("v", out var rv) && rv.ValueKind == JsonValueKind.True);
                return true;

            case "files":
                ToggleFiles();
                return true;

            case "drop":
                _ = HandleDropAsync(m.Clone());
                return true;

            case "chunk":
                OnDropChunk(m);
                return true;

            case "clip": // the remote computer copied text
                if (Session.VncNoClipboard) return true;
                // Only while this tab is in front and the window has the focus: otherwise the remote computer
                // could change what you paste elsewhere (e.g. into a terminal) without you noticing.
                if (!IsEffectivelyVisible || TopLevel.GetTopLevel(this) is not Window { IsActive: true })
                {
                    VncLog.Write("clipboard from the server ignored: tab not in front");
                    return true;
                }
                var text = Str(m, "text");
                if (text.Length > 0 && text.Length < 1_000_000) _ = SetClipboardAsync(text);
                return true;

            case "getclip": // "send clipboard" button: our clipboard to the remote computer
                if (!Session.VncNoClipboard) _ = SendClipboardToVnc();
                return true;

            case "shot":
                _ = SaveVncScreenshot(Str(m, "data"));
                return true;

            case "viewOnly":
                return true; // only for this tab; the saved setting is the session's

            case "fullscreen":
                RequestFullscreen(); // only this tab fills the screen; the window does that (MainWindow)
                return true;

            case "reconnect":
                Reconnect();
                return true;
        }
        return false;
    }

    /// <summary>
    /// The server offered only security types noVNC does not know ("Unsupported security types (types: 5,13)"):
    /// what they are and what to change on the server. Null for other reasons.
    /// </summary>
    static string? SecurityHint(string reason)
    {
        if (!reason.Contains("security type", StringComparison.OrdinalIgnoreCase)) return null;
        var mt = System.Text.RegularExpressions.Regex.Match(reason, @"types:\s*([\d,\s]+)");
        var types = mt.Success
            ? mt.Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => int.TryParse(x, out var n) ? n : -1).Where(n => n >= 0).ToList()
            : new List<int>();
        if (types.Count == 0) return Loc.T("Vnc_SecTypeHint");
        static string Name(int t) => t switch
        {
            1 => "None", 2 => "VNC password", 5 => "RA2 (RealVNC)", 6 => "RA2ne (RealVNC)",
            >= 7 and <= 15 => $"RealVNC ({t})", 16 => "Tight", 17 => "UltraVNC", 18 => "TLS", 19 => "VeNCrypt",
            20 => "SASL", 21 => "MD5", 22 => "XVP", >= 30 and <= 35 => $"Apple ({t})", 113 => "MS-Logon II",
            _ => t.ToString()
        };
        var list = string.Join(", ", types.Select(Name));
        return types.Any(t => t is >= 5 and <= 15)
            ? Loc.T("Vnc_RealVncHint", list)
            : Loc.T("Vnc_SecTypesHint", list);
    }

    async Task AnswerVncCredentials(JsonElement m)
    {
        var types = m.TryGetProperty("types", out var t) && t.ValueKind == JsonValueKind.Array
            ? t.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : new List<string> { "password" };
        var user = Session.User;
        if (types.Contains("username"))
        {
            var u = await Dialogs.Prompt(Session.Name, Loc.T("Vnc_User"), initial: user, owner: Owner);
            if (u == null) { Post(new { t = "disconnect" }); Disconnected(Loc.T("Conn_Cancelled")); return; }
            user = u.Trim();
        }
        string password = "";
        if (types.Contains("password"))
        {
            var canSave = Secrets.CanSave && AppData.Sessions.Any(x => x.Id == Session.Id);
            var r = await Dialogs.PromptEx(Session.Name, Loc.T("Vnc_Password", Session.Host + ":" + Session.Port), secret: true,
                rememberLabel: canSave ? Loc.T("Conn_RememberPassword", Secrets.StoreName) : null, owner: Owner);
            if (r == null) { Post(new { t = "disconnect" }); Disconnected(Loc.T("Conn_Cancelled")); return; }
            password = r.Value.Value;
            _vncPassword = password;
            if (r.Value.Remember && canSave)
            {
                Secrets.Forget(Session.ProtectedPassword);
                Session.ProtectedPassword = Secrets.Protect(password);
                AppData.SaveSessions();
            }
        }
        Post(new { t = "creds", user, password });
    }

    /// <summary>RealVNC's RSA key: trust on first use, a warning when it changes (like SSH host keys).</summary>
    async Task VerifyVncServer(string type, string keyB64)
    {
        bool ok;
        try
        {
            var key = Convert.FromBase64String(keyB64);
            var fp = Convert.ToBase64String(SHA256.HashData(key)).TrimEnd('=');
            var keyHost = VncKeyHost;
            ok = key.Length > 0 && await Task.Run(() => HostKeyVerifier.Verify(keyHost, Session.Port, "vnc-" + type.ToLowerInvariant(), fp));
        }
        catch { ok = false; }
        if (ok) Post(new { t = "approve" });
        else
        {
            Post(new { t = "disconnect" });
            Disconnected(Loc.T("Conn_HostKeyRejected"));
        }
    }

    async Task SendClipboardToVnc()
    {
        var cb = TopLevel.GetTopLevel(this)?.Clipboard;
        if (cb == null || State != TabState.Connected) return;
        string? text = null;
        try { text = await cb.TryGetTextAsync(); } catch { }
        if (string.IsNullOrEmpty(text)) return;
        text = StripControl(text, out _).Replace("\r\n", "\n");
        Post(new { t = "paste", text });
    }

    async Task SaveVncScreenshot(string dataUrl)
    {
        const string prefix = "data:image/png;base64,";
        if (!dataUrl.StartsWith(prefix) || Owner is not Window w) return;
        byte[] png;
        try { png = Convert.FromBase64String(dataUrl[prefix.Length..]); } catch { return; }
        var safe = string.Concat(Session.Name.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_'));
        var f = await w.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Loc.T("Vnc_Shot"),
            SuggestedFileName = $"{safe}-{DateTime.Now:yyyy-MM-dd_HHmmss}.png",
            DefaultExtension = "png",
            ShowOverwritePrompt = true,
            FileTypeChoices = new[] { new FilePickerFileType("PNG") { Patterns = new[] { "*.png" } } }
        });
        var path = f?.TryGetLocalPath();
        if (path == null) return;
        try { await File.WriteAllBytesAsync(path, png); }
        catch (Exception ex) { await Dialogs.Message(Loc.T("Vnc_Shot"), ex.Message, w); }
    }
}

/// <summary>
/// A file dropped on the VNC page, read piece by piece: each piece is asked from the page
/// (it reads the browser's File object) and arrives as base64. Read only, forward only.
/// </summary>
sealed class PageFileStream : Stream
{
    const int ChunkSize = 192 * 1024;
    readonly Func<int, long, int, byte[]> _fetch;
    readonly int _id;
    readonly long _length;
    long _pos;
    byte[] _buf = Array.Empty<byte>();
    int _bufPos;

    public PageFileStream(Func<int, long, int, byte[]> fetch, int id, long length)
    {
        _fetch = fetch;
        _id = id;
        _length = length;
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (_bufPos >= _buf.Length)
        {
            if (_pos >= _length) return 0;
            _buf = _fetch(_id, _pos, (int)Math.Min(ChunkSize, _length - _pos));
            _bufPos = 0;
            if (_buf.Length == 0) throw new IOException("the dropped file could not be read");
            _pos += _buf.Length;
        }
        int n = Math.Min(count, _buf.Length - _bufPos);
        Buffer.BlockCopy(_buf, _bufPos, buffer, offset, n);
        _bufPos += n;
        return n;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => _length;
    public override long Position { get => _pos - (_buf.Length - _bufPos); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
