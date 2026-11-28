using System.IO;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace HortonSSH;

public sealed class App : Application
{
    /// <summary>The terminal page (xterm.js inlined), shared with the WPF version.</summary>
    public static string TerminalHtml { get; private set; } = "";

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Default; // follow the system: light / dark

        using var s = typeof(App).Assembly.GetManifestResourceStream("HortonSSH.terminal.html")!;
        using var r = new StreamReader(s);
        TerminalHtml = r.ReadToEnd();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }
}
