using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SshDeck.Services;

namespace SshDeck.Views;

/// <summary>Small input box: text or password, optional "remember" checkbox.</summary>
public sealed class PromptDialog : Window
{
    readonly TextBox? _text;
    readonly PasswordBox? _pass;
    readonly CheckBox? _remember;

    public string Value => _pass?.Password ?? _text?.Text ?? "";
    public bool Remember => _remember?.IsChecked == true;

    PromptDialog(string title, string prompt, bool secret, string? rememberLabel, string initial)
    {
        Title = title;
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var sp = new StackPanel { Margin = new Thickness(14) };
        sp.Children.Add(new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });

        Control input;
        if (secret) { _pass = new PasswordBox { Padding = new Thickness(3) }; input = _pass; }
        else { _text = new TextBox { Text = initial, Padding = new Thickness(3) }; input = _text; }
        sp.Children.Add(input);

        if (rememberLabel != null)
        {
            _remember = new CheckBox { Content = rememberLabel, Margin = new Thickness(0, 10, 0, 0) };
            sp.Children.Add(_remember);
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var ok = new Button { Content = Loc.T("Btn_OK"), IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 3, 8, 3) };
        var cancel = new Button { Content = Loc.T("Btn_Cancel"), IsCancel = true, MinWidth = 80, Padding = new Thickness(8, 3, 8, 3) };
        ok.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        sp.Children.Add(buttons);

        Content = sp;
        Loaded += (_, _) => { input.Focus(); Keyboard.Focus(input); _text?.SelectAll(); };
    }

    /// <summary>Returns null if cancelled.</summary>
    public static (string Value, bool Remember)? Ask(Window? owner, string title, string prompt,
        bool secret = false, string? rememberLabel = null, string initial = "")
    {
        var d = new PromptDialog(title, prompt, secret, rememberLabel, initial);
        if (owner != null && owner.IsLoaded) d.Owner = owner;
        return d.ShowDialog() == true ? (d.Value, d.Remember) : null;
    }
}
