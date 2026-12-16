using System.IO;
using Avalonia;
using Avalonia.Controls;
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
    public static string VncHtml { get; private set; } = "";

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

        // Dialogs follow the look of the chosen layout (colors, rounded controls), like the main window.
        Window.WindowOpenedEvent.AddClassHandler<Window>((w, _) =>
        {
            if (w is Views.MainWindow) return;
            Views.Layouts.MainLayout.Current?.StyleDialog(w);
        });

        // Alt+Tab back to the program: the system may activate the main window while a dialog (e.g. a new
        // connection) is open over it. The open dialog is brought to the front instead, so typing and
        // Ctrl+V go into it without a click.
        Window.WindowOpenedEvent.AddClassHandler<Window>((w, _) =>
        {
            w.Activated += (_, _) =>
            {
                var top = w;
                while (top.OwnedWindows.LastOrDefault(o => o.IsVisible && o.IsDialog) is { } child) top = child;
                if (!ReferenceEquals(top, w)) Avalonia.Threading.Dispatcher.UIThread.Post(() => top.Activate());
            };
        });

        // Linux: many window managers draw no shadow or border, so a dialog melts into the dark main
        // window behind it. Every dialog gets a thin frame there (the main window does not need one).
        if (OperatingSystem.IsLinux())
            Window.WindowOpenedEvent.AddClassHandler<Window>((w, _) =>
            {
                if (w is Views.MainWindow || w.Content is not Control content || w.Tag as string == "framed") return;
                w.Tag = "framed";
                w.Content = null;
                w.Content = new Avalonia.Controls.Border
                {
                    BorderThickness = new Thickness(1),
                    BorderBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#A06A93AB")),
                    Child = content
                };
            });

        using var s = typeof(App).Assembly.GetManifestResourceStream("HortonSSH.terminal.html")!;
        using var r = new StreamReader(s);
        TerminalHtml = r.ReadToEnd();
        using var vs = typeof(App).Assembly.GetManifestResourceStream("HortonSSH.vnc.html")!;
        using var vr = new StreamReader(vs);
        VncHtml = vr.ReadToEnd();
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
        // Data folder: moved at this start (chosen last time), or the chosen one cannot be reached now
        if (Storage.MovedTo is { } moved) loadErrors.Add(Loc.T("DataLoc_Moved", moved));
        if (Storage.MoveError is { } moveErr) loadErrors.Add(Loc.T("DataLoc_MoveFailed", moveErr));
        if (Storage.DataDirMissing is { } missing) loadErrors.Add(Loc.T("DataLoc_Missing", missing, Storage.DataDir));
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
