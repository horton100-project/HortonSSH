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
        files = Loc.T("Vnc_Files"), filesTip = Loc.T("Vnc_FilesTip"),
        hasFiles = SshTarget != null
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

            case "clip": // the remote computer copied text
                if (Session.VncNoClipboard) return true;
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
