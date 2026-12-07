using System.IO;

namespace HortonSSH.Terminal;

/// <summary>
/// Step-by-step log of VNC tabs (vnc-debug.log in the data folder) while VNC is being brought up.
/// No passwords or screen data are written, only what happens (page, bridge, connection).
/// </summary>
static class VncLog
{
    static readonly object Lock = new();

    public static void Write(string text)
    {
        try
        {
            lock (Lock)
            {
                var path = Path.Combine(Services.Storage.DataDir, "vnc-debug.log");
                using var fs = Services.Storage.CreatePrivate(path, FileMode.Append);
                using var w = new StreamWriter(fs);
                w.WriteLine($"{DateTime.Now:HH:mm:ss.fff}  {text}");
            }
        }
        catch { }
    }
}
