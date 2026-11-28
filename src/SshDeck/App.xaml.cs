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

        AppData.LoadSettings();
        Theme.Apply(AppData.Settings.Theme);
        Theme.WatchSystem();
        Loc.Apply(string.IsNullOrEmpty(AppData.Settings.Language) ? Loc.DefaultLanguage() : AppData.Settings.Language);
        AppData.LoadData();

        using (var s = typeof(App).Assembly.GetManifestResourceStream("SshDeck.Web.terminal.html")!)
        using (var r = new StreamReader(s))
            TerminalHtml = r.ReadToEnd();

        try
        {
            // Keep WebView2's cache out of the exe folder (which may be read-only / on the desktop).
            var udf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SshDeck", "WebView2");
            WebEnvironment = await CoreWebView2Environment.CreateAsync(null, udf);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Loc.T("Err_WebView2") + "\n\n" + ex.Message, "SshDeck", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        var w = new MainWindow();
        MainWindow = w;
        w.Show();
    }

    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Storage.DataDir);
            File.AppendAllText(Path.Combine(Storage.DataDir, "error.log"), $"[{DateTime.Now:s}] {e.Exception}\n\n");
        }
        catch { }
        MessageBox.Show(e.Exception.Message, "SshDeck – error", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
