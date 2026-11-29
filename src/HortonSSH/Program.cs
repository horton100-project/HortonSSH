using System.Runtime.InteropServices;
using Avalonia;

namespace HortonSSH;

static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (OperatingSystem.IsLinux()) LinuxWebViewFix();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();

    [DllImport("libc", SetLastError = true)]
    static extern int setenv(string name, string value, int overwrite);

    /// <summary>
    /// WebKitGTK's DMA-BUF renderer shows only a white area on machines without a real GPU
    /// (virtual machines, remote desktop). The older renderer works everywhere. Set in the C
    /// environment (setenv), because WebKit reads it there, not from .NET's copy.
    /// Can be overridden by setting the variable before starting the program.
    /// </summary>
    static void LinuxWebViewFix()
    {
        const string name = "WEBKIT_DISABLE_DMABUF_RENDERER";
        if (Environment.GetEnvironmentVariable(name) != null) return;
        try { setenv(name, "1", 0); } catch { }
        Environment.SetEnvironmentVariable(name, "1");
    }
}
