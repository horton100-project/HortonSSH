using System.IO;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using HortonSSH.Services;
using HortonSSH.Terminal;
using HortonSSH.Views;

namespace HortonSSH;

public sealed class App : Application
{
    /// <summary>The terminal page (xterm.js inlined), shared with the WPF version.</summary>
    public static string TerminalHtml { get; private set; } = "";

    public override void Initialize()
    {
        Styles.Add(AppTheme.Create());
        AppTheme.Watch(this);

        // Errors are written to error.log instead of closing the window silently.
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Log(e.Exception);
            e.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, e) => { Log(e.Exception); e.SetObserved(); };

        using var s = typeof(App).Assembly.GetManifestResourceStream("HortonSSH.terminal.html")!;
        using var r = new StreamReader(s);
        TerminalHtml = r.ReadToEnd();
    }

    public static void Log(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Storage.DataDir);
            File.AppendAllText(Path.Combine(Storage.DataDir, "error.log"), $"[{DateTime.Now:s}] {ex}\n\n");
        }
        catch { }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var loadErrors = new List<string>();
        Storage.LoadFailed += loadErrors.Add;

        if (OperatingSystem.IsWindows()) Updater.CleanupOld(); // the previous exe left by an update
        AppInfo.MigrateFromOldName();   // SshDeck -> Horton SSH, once (Windows)
        Storage.TightenExisting(TerminalView.LogFolder); // Linux / macOS: 0600 / 0700
        AppData.LoadSettings();
        AppTheme.Apply(AppData.Settings.Theme);
        Loc.Apply(string.IsNullOrEmpty(AppData.Settings.Language) ? Loc.DefaultLanguage() : AppData.Settings.Language);
        Backup.ApplyPendingRestore();   // a restore chosen last time, before anything is loaded
        AppData.LoadData();
        Storage.LoadFailed -= loadErrors.Add;
        Storage.Saved += Backup.Changed;

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var w = new MainWindow();
            desktop.MainWindow = w;
            if (loadErrors.Count > 0)
                w.Opened += async (_, _) => await Dialogs.Message(AppInfo.Name, string.Join("\n", loadErrors));
        }
        base.OnFrameworkInitializationCompleted();
    }
}
