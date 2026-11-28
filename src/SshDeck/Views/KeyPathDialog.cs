using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using SshDeck.Services;

namespace SshDeck.Views;

/// <summary>
/// Asks where a private key file is on this computer (after an import, or when the saved path is gone).
/// </summary>
public sealed class KeyPathDialog : Window
{
    /// <summary>Folder of the last chosen key: the next key is probably next to it.</summary>
    static string? _lastDir;

    readonly TextBox _path;
    readonly TextBlock _error;
    readonly string _fileName;

    public string Result => _path.Text.Trim();

    KeyPathDialog(IReadOnlyList<string> sessionNames, string? originalPath)
    {
        Title = Loc.T("Key_Title");
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _fileName = SafeFileName(originalPath);

        const int maxNames = 8;
        var names = string.Join("\n", sessionNames.Take(maxNames).Select(n => "• " + n));
        if (sessionNames.Count > maxNames) names += "\n" + Loc.T("Key_AndMore", sessionNames.Count - maxNames);

        var text = Loc.T("Key_Text", names);
        if (!string.IsNullOrEmpty(originalPath)) text += "\n\n" + Loc.T("Key_Original", originalPath);

        var sp = new StackPanel { Margin = new Thickness(14) };
        sp.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });

        var row = new DockPanel();
        var browse = new Button { Content = Loc.T("Key_Browse"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(8, 3, 8, 3) };
        DockPanel.SetDock(browse, Dock.Right);
        _path = new TextBox { Text = Guess(originalPath), Padding = new Thickness(3) };
        row.Children.Add(browse);
        row.Children.Add(_path);
        sp.Children.Add(row);

        _error = new TextBlock { Foreground = Brushes.IndianRed, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        sp.Children.Add(_error);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var ok = new Button { Content = Loc.T("Btn_OK"), IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 3, 8, 3) };
        var later = new Button { Content = Loc.T("Key_Later"), IsCancel = true, MinWidth = 80, Padding = new Thickness(8, 3, 8, 3) };
        buttons.Children.Add(ok);
        buttons.Children.Add(later);
        sp.Children.Add(buttons);

        browse.Click += (_, _) => Browse();
        ok.Click += (_, _) =>
        {
            var p = Environment.ExpandEnvironmentVariables(Result);
            if (p.Length == 0 || !File.Exists(p))
            {
                _error.Text = Loc.T("Key_NotFound");
                _error.Visibility = Visibility.Visible;
                return;
            }
            _lastDir = Path.GetDirectoryName(p);
            DialogResult = true;
        };

        Content = sp;
        Loaded += (_, _) => { if (_path.Text.Length == 0) Browse(); else _path.Focus(); };
    }

    void Browse()
    {
        var dlg = new OpenFileDialog
        {
            Title = Loc.T("Key_Title"),
            Filter = Loc.T("Session_KeyFilter") + "|*.ppk;id_*;*.pem;*.key|*.*|*.*",
            FileName = _fileName,
            InitialDirectory = _lastDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh")
        };
        if (dlg.ShowDialog(this) == true)
        {
            _path.Text = dlg.FileName;
            _error.Visibility = Visibility.Collapsed;
        }
    }

    static string SafeFileName(string? path)
    {
        try { return Path.GetFileName(path ?? ""); } catch { return ""; }
    }

    /// <summary>Same path if it exists here; else a file with the same name in the last used folder or in ~/.ssh.</summary>
    static string Guess(string? original)
    {
        if (string.IsNullOrWhiteSpace(original)) return "";
        try
        {
            if (File.Exists(Environment.ExpandEnvironmentVariables(original))) return original;
            var name = Path.GetFileName(original);
            if (name.Length == 0) return "";
            var dirs = new[] { _lastDir, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh") };
            foreach (var d in dirs)
            {
                if (d == null) continue;
                var p = Path.Combine(d, name);
                if (File.Exists(p)) return p;
            }
        }
        catch { }
        return "";
    }

    /// <summary>Returns the chosen key path, or null if the user chose "Later".</summary>
    public static string? Ask(Window? owner, IReadOnlyList<string> sessionNames, string? originalPath)
    {
        var d = new KeyPathDialog(sessionNames, originalPath);
        if (owner != null && owner.IsLoaded) d.Owner = owner;
        return d.ShowDialog() == true ? d.Result : null;
    }
}
