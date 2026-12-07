using System.IO;
using System.Text;

namespace HortonSSH.Terminal;

/// <summary>
/// Step-by-step log of VNC tabs (vnc-debug.log in the data folder), only while Tools > "VNC debug log" is on.
/// No passwords or screen data are written, only what happens (page, bridge, connection).
/// UTF-8 with BOM, so Notepad and PowerShell show accented letters. Each start of the program begins a new
/// log; the previous one is kept as vnc-debug.log.old (also when one grows above 2 MB).
/// </summary>
static class VncLog
{
    static readonly object Lock = new();
    static bool _started;
    const long MaxBytes = 2 * 1024 * 1024;

    public static string FilePath => Path.Combine(Services.Storage.DataDir, "vnc-debug.log");

    public static void Write(string text)
    {
        if (!Services.AppData.Settings.VncDebugLog) return;
        try
        {
            lock (Lock)
            {
                var path = FilePath;
                var fi = new FileInfo(path);
                if (fi.Exists && (!_started || fi.Length > MaxBytes)) File.Move(path, path + ".old", overwrite: true);
                _started = true;
                using var fs = Services.Storage.CreatePrivate(path, FileMode.Append);
                using var w = new StreamWriter(fs, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                w.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {text}");
            }
        }
        catch { }
    }
}
