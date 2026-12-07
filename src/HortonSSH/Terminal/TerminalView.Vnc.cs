using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using HortonSSH.Services;
using HortonSSH.Views;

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

    void LoadVncPage()
    {
        VncLog.Write($"--- VNC tab {Session.Host}:{Session.Port}, page html {App.VncHtml.Length} chars");
        _vnc ??= new VncBridge(App.VncHtml);
        VncLog.Write("bridge listening, navigate to " + _vnc.PageUrl.Replace(_vnc.PageUrl.Split('/')[3], "<token>"));
        _vnc.TargetError += err => Dispatcher.UIThread.Post(() =>
        {
            if (State != TabState.Disconnected) Disconnected(Loc.T("Vnc_ConnectFailed", Session.Host, Session.Port, err));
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
        connecting = Loc.T("Vnc_Connecting", Session.Host + ":" + Session.Port)
    });

    async Task ConnectVncAsync()
    {
        if (_vnc == null) { Disconnected("VNC"); return; }
        var host = Session.Host.Trim();
        var port = Session.Port;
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

        // The saved password (if any) goes along; noVNC uses it only if the server asks.
        var password = _vncAskPassword ? null : _vncPassword ?? Secrets.Unprotect(Session.ProtectedPassword);
        Post(new
        {
            t = "connect",
            url = _vnc.WsUrl,
            user = Session.User,
            password = password ?? "",
            viewOnly = Session.VncViewOnly
        });
        await Task.CompletedTask;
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
                if (!was && why.Contains("security type", StringComparison.OrdinalIgnoreCase)) info += "\n\n" + Loc.T("Vnc_SecTypeHint");
                Disconnected(info, retry: was && !clean);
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

            case "clip": // the remote computer copied text
                var text = Str(m, "text");
                if (text.Length > 0 && text.Length < 1_000_000) _ = SetClipboardAsync(text);
                return true;

            case "getclip": // "send clipboard" button: our clipboard to the remote computer
                _ = SendClipboardToVnc();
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
            ok = key.Length > 0 && await Task.Run(() => HostKeyVerifier.Verify(Session.Host.Trim(), Session.Port, "vnc-" + type.ToLowerInvariant(), fp));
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
