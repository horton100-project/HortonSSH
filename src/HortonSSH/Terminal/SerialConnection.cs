using System.IO.Ports;
using System.Text;
using HortonSSH.Models;

namespace HortonSSH.Terminal;

/// <summary>What a terminal tab talks to: an SSH shell or a serial port.</summary>
public interface ITerminalConnection : IDisposable
{
    /// <summary>Text received (UTF-8 decoded). Background thread.</summary>
    event Action<string>? Output;

    /// <summary>Connection ended. Argument: error text, or null for a normal end. Background thread.</summary>
    event Action<string?>? Closed;

    void Send(string text);
    void Resize(uint cols, uint rows);
}

/// <summary>
/// Serial console (COM port), e.g. a MikroTik or a switch on a USB console cable.
/// Open() is blocking – call it from a background thread.
/// </summary>
public sealed class SerialConnection : ITerminalConnection
{
    readonly SerialPort _port;
    readonly string _name;
    readonly string _goneMessage;
    readonly Decoder _decoder = Encoding.UTF8.GetDecoder();
    readonly object _lock = new();
    Timer? _watch;
    int _closed;

    public event Action<string>? Output;
    public event Action<string?>? Closed;

    /// <param name="goneMessage">Shown when the port disappears (USB cable unplugged).</param>
    public SerialConnection(SessionEntry s, string goneMessage)
    {
        _name = s.ComPort;
        _goneMessage = goneMessage;
        _port = new SerialPort(s.ComPort, s.BaudRate, s.Parity, s.DataBits, s.StopBits)
        {
            Handshake = s.Handshake,
            DtrEnable = true,                      // like PuTTY: some console cables need DTR
            ReadTimeout = SerialPort.InfiniteTimeout,
            WriteTimeout = 3000
        };
        // RTS is driven by the port itself when hardware flow control is on.
        if (s.Handshake is not (Handshake.RequestToSend or Handshake.RequestToSendXOnXOff))
            _port.RtsEnable = true;
    }

    public void Open()
    {
        _port.DataReceived += OnData;
        _port.Open();
        // A USB serial adapter can disappear without any error event: check every 2 seconds.
        _watch = new Timer(_ => Check(), null, 2000, 2000);
    }

    void Check()
    {
        try
        {
            if (!_port.IsOpen || !SerialPort.GetPortNames().Contains(_name, StringComparer.OrdinalIgnoreCase))
                FireClosed(_goneMessage);
        }
        catch { }
    }

    void OnData(object sender, SerialDataReceivedEventArgs e)
    {
        try
        {
            int n = _port.BytesToRead;
            if (n <= 0) return;
            var buf = new byte[n];
            int r = _port.Read(buf, 0, n);
            string text;
            lock (_lock)
            {
                // The decoder keeps a split multi-byte UTF-8 character until the rest arrives.
                var chars = new char[_decoder.GetCharCount(buf, 0, r)];
                _decoder.GetChars(buf, 0, r, chars, 0);
                text = new string(chars);
            }
            if (text.Length > 0) Output?.Invoke(text);
        }
        catch (Exception ex)
        {
            FireClosed(ex.Message);
        }
    }

    public void Send(string text)
    {
        try
        {
            var b = Encoding.UTF8.GetBytes(text);
            _port.Write(b, 0, b.Length);
        }
        catch (Exception ex)
        {
            FireClosed(ex.Message);
        }
    }

    /// <summary>Serial BREAK signal (e.g. Cisco ROMMON / password recovery).</summary>
    public void SendBreak()
    {
        try
        {
            _port.BreakState = true;
            Thread.Sleep(300);
            _port.BreakState = false;
        }
        catch (Exception ex)
        {
            FireClosed(ex.Message);
        }
    }

    public void Resize(uint cols, uint rows) { /* a serial line has no window size */ }

    void FireClosed(string? error)
    {
        if (Interlocked.Exchange(ref _closed, 1) == 0)
            Closed?.Invoke(error);
    }

    public void Dispose()
    {
        _closed = 1;
        _watch?.Dispose();
        _port.DataReceived -= OnData;
        try { if (_port.IsOpen) _port.Close(); } catch { }
        try { _port.Dispose(); } catch { }
    }
}
