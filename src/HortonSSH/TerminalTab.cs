using System.IO;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Renci.SshNet;
using HortonSSH.Models;
using HortonSSH.Services;
using HortonSSH.Views;

namespace HortonSSH.Terminal;

/// <summary>
/// One terminal tab: the shared xterm.js page in the system web view
/// (WebView2 on Windows, WebKit on macOS, WebKitGTK on Linux) plus one SSH connection.
/// Page → host: invokeCSharpAction(json). Host → page: hostMsg(obj).
/// </summary>
public sealed class TerminalTab : UserControl, IDisposable
{
    readonly NativeWebView _web = new();
    readonly SessionEntry _session;
    readonly Window _owner;
    SshConnection? _conn;
    bool _loaded, _started, _disposed;
    uint _cols = 80, _rows = 24;

    readonly StringBuilder _out = new();
    readonly object _outLock = new();
    bool _flushQueued;

    public SessionEntry Session => _session;

    public TerminalTab(SessionEntry session, Window owner)
    {
        _session = session;
        _owner = owner;
        Content = _web;

        _web.AdapterCreated += (_, _) =>
        {
            if (_loaded) return;
            _loaded = true;
            _web.NavigateToString(App.TerminalHtml);
        };
        _web.NavigationCompleted += async (_, _) =>
        {
            // In case the first "ready" was sent before the bridge existed.
            await Js("window.__avalonia = true; if (window.hostReady) window.hostReady();");
            SendTheme();
        };
        _web.WebMessageReceived += (_, e) => OnMessage(e.Body);
        ActualThemeVariantChanged += (_, _) => SendTheme();
    }

    // ---------- page → host ----------

    void OnMessage(string? body)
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

        var type = m.TryGetProperty("t", out var t) ? t.GetString() : null;
        switch (type)
        {
            case "ready":
                ReadSize(m);
                if (!_started)
                {
                    _started = true;
                    _ = StartAsync();
                }
                break;
            case "resize":
                ReadSize(m);
                _conn?.Resize(_cols, _rows);
                break;
            case "in":
                _conn?.Send(m.GetProperty("d").GetString() ?? "");
                break;
            case "copy":
                _ = CopyAsync(m.GetProperty("d").GetString() ?? "");
                break;
            case "paste":
                _ = PasteAsync();
                break;
        }
    }

    void ReadSize(JsonElement m)
    {
        if (m.TryGetProperty("cols", out var c) && c.TryGetUInt32(out var cols) && cols > 0) _cols = cols;
        if (m.TryGetProperty("rows", out var r) && r.TryGetUInt32(out var rows) && rows > 0) _rows = rows;
    }

    async Task CopyAsync(string text)
    {
        var cb = TopLevel.GetTopLevel(this)?.Clipboard;
        if (cb != null && text.Length > 0) await cb.SetTextAsync(text);
    }

    async Task PasteAsync()
    {
        var cb = TopLevel.GetTopLevel(this)?.Clipboard;
        if (cb == null || _conn == null) return;
        var text = await cb.TryGetTextAsync();
        if (!string.IsNullOrEmpty(text)) _conn.Send(text.Replace("\r\n", "\r").Replace("\n", "\r"));
    }

    // ---------- host → page ----------

    async Task Js(string script)
    {
        if (_disposed) return;
        try { await _web.InvokeScript(script); } catch { /* page not ready / closed */ }
    }

    Task Send(object message) => Js("window.hostMsg && window.hostMsg(" + JsonSerializer.Serialize(message) + ")");

    void SendTheme() => _ = Send(new { t = "theme", dark = ActualThemeVariant == ThemeVariant.Dark });

    public void FocusTerminal() => _ = Send(new { t = "focus" });

    /// <summary>Terminal output, any thread. Merged into one script call per UI frame.</summary>
    void Write(string text)
    {
        lock (_outLock)
        {
            _out.Append(text);
            if (_flushQueued) return;
            _flushQueued = true;
        }
        Dispatcher.UIThread.Post(() => _ = FlushAsync());
    }

    async Task FlushAsync()
    {
        await Task.Delay(8);
        string chunk;
        lock (_outLock)
        {
            chunk = _out.ToString();
            _out.Clear();
            _flushQueued = false;
        }
        if (chunk.Length > 0) await Send(new { t = "out", d = chunk });
    }

    // ---------- connection ----------

    async Task StartAsync()
    {
        var s = _session;
        var user = s.User;
        if (string.IsNullOrWhiteSpace(user))
        {
            user = await Dialogs.Prompt(s.Name, Loc.T("Conn_LoginAs"), owner: _owner) ?? "";
            if (user.Length == 0) { Write(Loc.T("Conn_Cancelled") + "\r\n"); return; }
        }
        if (s.JumpSessionId != null)
            Write("\x1b[33m" + Loc.T("Pv_JumpNotYet") + "\x1b[0m\r\n");

        string? password = null;
        PrivateKeyFile? key = null;
        if (s.Auth == AuthKind.PrivateKey && !string.IsNullOrWhiteSpace(s.KeyPath))
        {
            var pass = Secrets.Unprotect(s.ProtectedKeyPassphrase);
            try { key = pass == null ? new PrivateKeyFile(s.KeyPath) : new PrivateKeyFile(s.KeyPath, pass); }
            catch (Exception) when (File.Exists(s.KeyPath))
            {
                var p = await Dialogs.Prompt(s.Name, Loc.T("Conn_KeyPassphrase", Path.GetFileName(s.KeyPath)), secret: true, owner: _owner);
                if (p == null) { Write(Loc.T("Conn_Cancelled") + "\r\n"); return; }
                try { key = new PrivateKeyFile(s.KeyPath, p); }
                catch (Exception ex) { Write($"\x1b[31m{Loc.T("Conn_KeyError")} {ex.Message}\x1b[0m\r\n"); return; }
            }
            catch (Exception) { Write($"\x1b[31m{Loc.T("Conn_KeyNotFound", s.KeyPath)}\x1b[0m\r\n"); return; }
        }
        else
        {
            password = Secrets.Unprotect(s.ProtectedPassword);
            if (password == null)
            {
                password = await Dialogs.Prompt(s.Name, Loc.T("Conn_PasswordFor", $"{user}@{s.Host}"), secret: true, owner: _owner);
                if (password == null) { Write(Loc.T("Conn_Cancelled") + "\r\n"); return; }
            }
        }

        Write($"\x1b[90m{Loc.T("Conn_Connecting", $"{user}@{s.Host}:{s.Port}")}\x1b[0m\r\n");
        var conn = new SshConnection(s, user)
        {
            KeepAlive = TimeSpan.FromSeconds(Math.Max(0, s.KeepAliveSeconds)),
            VerifyHostKey = HostKeyVerifier.Verify,
            AskPrompt = (hop, prompt, echo) => Dialogs.OnUi(() => Dialogs.Prompt(hop, prompt, secret: !echo, owner: _owner))
        };
        conn.Output += Write;
        conn.Closed += err => Write(err == null
            ? $"\r\n\x1b[90m[{Loc.T("Conn_Closed")}]\x1b[0m\r\n"
            : $"\r\n\x1b[31m[{Loc.T("Conn_Closed")}: {err}]\x1b[0m\r\n");
        _conn = conn;

        uint cols = _cols, rows = _rows;
        try
        {
            await Task.Run(() => conn.Connect(password, key, cols, rows));
            if (cols != _cols || rows != _rows) conn.Resize(_cols, _rows);
        }
        catch (Exception ex)
        {
            Write($"\x1b[31m{ex.Message}\x1b[0m\r\n");
            _conn = null;
            conn.Dispose();
        }
        FocusTerminal();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _conn?.Dispose(); } catch { }
        _conn = null;
    }
}
