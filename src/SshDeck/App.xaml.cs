using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using SshDeck.Services;

namespace SshDeck;

public partial class App : Application
{
    /// <summary>Shared WebView2 environment for all terminal tabs (one browser process).</summary>
    public static CoreWebView2Environment WebEnvironment { get; private set; } = null!;

    /// <summary>The terminal page (xterm.js inlined), loaded once from the embedded resource.</summary>
    public static string TerminalHtml { get; private set; } = "";

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;

        Updater.CleanupOld();          // the previous exe left by an update
        AppInfo.MigrateFromOldName();   // SshDeck -> Horton SSH, once
        AppData.LoadSettings();
        Theme.Apply(AppData.Settings.Theme);
        Theme.WatchSystem();
        Loc.Apply(string.IsNullOrEmpty(AppData.Settings.Language) ? Loc.DefaultLanguage() : AppData.Settings.Language);
        Backup.ApplyPendingRestore();   // a restore chosen last time, before anything is loaded
        AppData.LoadData();

        using (var s = typeof(App).Assembly.GetManifestResourceStream("SshDeck.Web.terminal.html")!)
        using (var r = new StreamReader(s))
            TerminalHtml = r.ReadToEnd();

        try
        {
            // Keep WebView2's cache out of the exe folder (which may be read-only / on the desktop).
            var udf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.FolderName, "WebView2");
            WebEnvironment = await CoreWebView2Environment.CreateAsync(null, udf);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Loc.T("Err_WebView2") + "\n\n" + ex.Message, AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        var w = new MainWindow();
        MainWindow = w;
        w.Show();
        Backup.Startup();
    }

    string? _lastError;
    DateTime _lastErrorAt;
    bool _showingError;

    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Storage.DataDir);
            File.AppendAllText(Path.Combine(Storage.DataDir, "error.log"), $"[{DateTime.Now:s}] {e.Exception}\n\n");
        }
        catch { }
        e.Handled = true;

        // The same error repeating (e.g. on every redraw) must not flood the screen with windows.
        var msg = e.Exception.Message;
        if (_showingError || (msg == _lastError && DateTime.Now - _lastErrorAt < TimeSpan.FromSeconds(10))) return;
        _lastError = msg;
        _lastErrorAt = DateTime.Now;
        _showingError = true;
        try { MessageBox.Show(msg + "\n\n" + Loc.T("Err_LogHint"), AppInfo.Name + " – error", MessageBoxButton.OK, MessageBoxImage.Error); }
        finally { _showingError = false; }
    }
}
