using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace HortonSSH;

/// <summary>Small dialogs built in code (Avalonia has no MessageBox).</summary>
public static class Dialogs
{
    static Window Make(string title, Control body, params Button[] buttons) => new()
    {
        Title = title,
        SizeToContent = SizeToContent.WidthAndHeight,
        CanResize = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 12,
            Children =
            {
                body,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { buttons[0], buttons.Length > 1 ? (Control)buttons[1] : new Panel() }
                }
            }
        }
    };

    static TextBlock Text(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 520 };

    /// <summary>Asks a text (secret = password). Null = cancelled.</summary>
    public static async Task<string?> Prompt(Window owner, string title, string text, bool secret)
    {
        var tb = new TextBox { MinWidth = 340, PasswordChar = secret ? '●' : '\0' };
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 90 };
        var cancel = new Button { Content = "Mégse", IsCancel = true, MinWidth = 90 };
        var w = Make(title, new StackPanel { Spacing = 8, Children = { Text(text), tb } }, ok, cancel);
        string? result = null;
        ok.Click += (_, _) => { result = tb.Text ?? ""; w.Close(); };
        cancel.Click += (_, _) => w.Close();
        w.Opened += (_, _) => tb.Focus();
        await w.ShowDialog(owner);
        return result;
    }

    public static async Task<bool> YesNo(Window owner, string title, string text)
    {
        var yes = new Button { Content = "Igen", MinWidth = 90 };
        var no = new Button { Content = "Nem", IsCancel = true, IsDefault = true, MinWidth = 90 };
        var w = Make(title, Text(text), yes, no);
        bool result = false;
        yes.Click += (_, _) => { result = true; w.Close(); };
        no.Click += (_, _) => w.Close();
        await w.ShowDialog(owner);
        return result;
    }
}
