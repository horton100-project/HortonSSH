using System.IO;
using System.Text;
using Renci.SshNet;
using Renci.SshNet.Common;
using HortonSSH.Models;

namespace HortonSSH.Terminal;

/// <summary>
/// One interactive SSH shell (one tab). Wraps SSH.NET; the jump hosts are handled by SshRoute.
/// Connect() is blocking – call it from a background thread.
/// </summary>
public sealed class SshConnection : ITerminalConnection
{
    readonly SessionEntry _session;
    readonly string _user;
    readonly SshRoute _route = new();
    SshClient? _client;
    ShellStream? _shell;
    readonly Decoder _decoder = Encoding.UTF8.GetDecoder();
    readonly object _decLock = new();
    int _closedFired;

    /// <summary>Text received from the server (already UTF-8 decoded). Raised on a background thread.</summary>
    public event Action<string>? Output;

    /// <summary>Connection ended. Argument: error text or null for a normal logout. Background thread.</summary>
    public event Action<string?>? Closed;

    public Func<string, int, string, string, bool>? VerifyHostKey
    {
        get => _route.VerifyHostKey;
        set => _route.VerifyHostKey = value;
    }

    public Func<string, string, bool, string?>? AskPrompt
    {
        get => _route.AskPrompt;
        set => _route.AskPrompt = value;
    }

    /// <summary>Password asked only when a server wants it (after the SSH agent keys). See SshRoute.AskPassword.</summary>
    public Func<SessionEntry, string, string?>? AskPassword
    {
        get => _route.AskPassword;
        set => _route.AskPassword = value;
    }

    /// <summary>Passwords typed in during this login, by session id.</summary>
    public Dictionary<Guid, string> AskedPasswords => _route.AskedPasswords;

    public TimeSpan KeepAlive
    {
        get => _route.KeepAlive;
        set => _route.KeepAlive = value;
    }

    /// <summary>Jump hosts to go through, outermost first.</summary>
    public List<JumpHop> Jumps => _route.Jumps;

    /// <summary>The hop being connected right now (for error messages).</summary>
    public SessionEntry? CurrentHop => _route.CurrentHop;

    readonly List<ForwardedPort> _tunnels = new();

    /// <summary>
    /// Starts the local port forwards on the connected client. Listens on 127.0.0.1 only, so nobody
    /// else on the network can use them. Returns the error text per tunnel (null = started).
    /// onError is raised (background thread) when a forwarded connection fails later, e.g. connection refused.
    /// </summary>
    public List<(TunnelEntry Tunnel, Exception? Error)> StartTunnels(IEnumerable<TunnelEntry> tunnels, Action<TunnelEntry, string> onError)
    {
        var result = new List<(TunnelEntry, Exception?)>();
        var c = _client;
        if (c == null) return result;
        foreach (var t in tunnels)
        {
            ForwardedPort f;
            try
            {
                f = t.Kind switch
                {
                    TunnelKind.Dynamic => new ForwardedPortDynamic("127.0.0.1", (uint)t.LocalPort),
                    // -R: the server listens on its own localhost only (like OpenSSH without GatewayPorts)
                    TunnelKind.Remote => new ForwardedPortRemote("localhost", (uint)t.LocalPort, t.RemoteHost, (uint)t.RemotePort),
                    _ => new ForwardedPortLocal("127.0.0.1", (uint)t.LocalPort, t.RemoteHost, (uint)t.RemotePort)
                };
            }
            catch (Exception ex) // e.g. the -R target name cannot be resolved here
            {
                result.Add((t, ex));
                continue;
            }
            f.Exception += (_, e) => onError(t, e.Exception?.Message ?? "");
            try
            {
                c.AddForwardedPort(f);
                f.Start();
                _tunnels.Add(f);
                result.Add((t, null));
            }
            catch (Exception ex)
            {
                try { c.RemoveForwardedPort(f); } catch { }
                try { f.Dispose(); } catch { }
                result.Add((t, ex));
            }
        }
        return result;
    }

    public bool IsConnected => _shell != null && (_client ?? _sharedClient)?.IsConnected == true;

    /// <summary>
    /// For the AI assistant (only when the user turned "send system type" on): the remote OS and shell,
    /// e.g. "Ubuntu 24.04.1 LTS, shell: bash". Runs one short command on the logged-in connection
    /// (no new login). Null when it cannot be told (e.g. a Windows server). Blocking.
    /// </summary>
    public string? DescribeSystem()
    {
        var c = _client ?? _sharedClient;
        if (c?.IsConnected != true) return null;
        using var cmd = c.CreateCommand("sh -c '. /etc/os-release 2>/dev/null && echo \"$PRETTY_NAME\" || uname -sr; echo \"${SHELL##*/}\"'");
        cmd.CommandTimeout = TimeSpan.FromSeconds(5);
        var lines = (cmd.Execute() ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0 || lines[0].Length > 100) return null;
        return lines.Length > 1 && lines[1].Length < 30 ? $"{lines[0]}, shell: {lines[1]}" : lines[0];
    }

    public SshConnection(SessionEntry session, string user)
    {
        _session = session;
        _user = user;
        _route.Error += FireClosed;
    }

    /// <summary>A second shell on another tab's (or pane's) logged-in connection: no new login.</summary>
    public static SshConnection ShareOf(SshConnection parent) =>
        new(parent._session, parent._user) { _sharedClient = parent._client };

    SshClient? _sharedClient;

    /// <summary>Opens the shell on the shared connection (ShareOf). Blocking – call from a background thread.</summary>
    public void ConnectShared(uint cols, uint rows)
    {
        var client = _sharedClient ?? throw new InvalidOperationException("no connection to share");
        if (!client.IsConnected) throw new SshConnectionException("the shared connection is closed");
        var shell = client.CreateShellStream("xterm-256color", cols, rows, 0, 0, 64 * 1024);
        shell.DataReceived += (_, e) => OnData(e.Data);
        shell.Closed += (_, _) => FireClosed(null);
        client.ErrorOccurred += (_, e) => FireClosed(e.Exception?.Message);
        _shell = shell;
    }

    public void Connect(string? password, PrivateKeyFile? key, uint cols, uint rows)
    {
        var client = _route.Connect(_session, _user, password, key, info => new SshClient(info));
        _client = client;

        var shell = client.CreateShellStream("xterm-256color", cols, rows, 0, 0, 64 * 1024);
        shell.DataReceived += (_, e) => OnData(e.Data);
        shell.Closed += (_, _) => FireClosed(null);
        _shell = shell;
    }

    void OnData(byte[] data)
    {
        string text;
        lock (_decLock)
        {
            // Decoder keeps partial multi-byte UTF-8 sequences between chunks.
            var chars = new char[_decoder.GetCharCount(data, 0, data.Length)];
            _decoder.GetChars(data, 0, data.Length, chars, 0);
            text = new string(chars);
        }
        if (text.Length > 0) Output?.Invoke(text);
    }

    void FireClosed(string? error)
    {
        if (Interlocked.Exchange(ref _closedFired, 1) == 0)
            Closed?.Invoke(error);
    }

    public void Send(string text)
    {
        var s = _shell;
        if (s == null) return;
        try
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            s.Write(bytes, 0, bytes.Length);
            s.Flush();
        }
        catch (Exception ex) when (ex is ObjectDisposedException or SshException or IOException or InvalidOperationException)
        {
            FireClosed(ex.Message);
        }
    }

    public void Resize(uint cols, uint rows)
    {
        try { _shell?.ChangeWindowSize(cols, rows, 0, 0); }
        catch { /* not fatal */ }
    }

    public void Dispose()
    {
        _closedFired = 1; // no Closed event during intentional dispose
        foreach (var f in _tunnels)
        {
            try { f.Stop(); } catch { }
            try { f.Dispose(); } catch { }
        }
        _tunnels.Clear();
        try { _shell?.Dispose(); } catch { }
        _route.Dispose();  // target, tunnels, jump hosts (nothing for a shared shell: the connection is the other tab's)
        _sharedClient = null;
        _shell = null;
        _client = null;
    }
}
