using System.IO;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.Themes.Fluent;

namespace HortonSSH;

public sealed class App : Application
{
    /// <summary>The terminal page (xterm.js inlined), shared with the WPF version.</summary>
    public static string TerminalHtml { get; private set; } = "";

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());

        // Prototype: log errors instead of closing the window silently.
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Log(e.Exception);
            e.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, e) => { Log(e.Exception); e.SetObserved(); };
        RequestedThemeVariant = ThemeVariant.Default; // follow the system: light / dark

        using var s = typeof(App).Assembly.GetManifestResourceStream("HortonSSH.terminal.html")!;
        using var r = new StreamReader(s);
        TerminalHtml = r.ReadToEnd();
    }

    /// <summary>error.log in the data folder.</summary>
    public static void Log(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Store.DataDir);
            File.AppendAllText(Path.Combine(Store.DataDir, "error-preview.log"), $"[{DateTime.Now:s}] {ex}\n\n");
        }
        catch { }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }
}
