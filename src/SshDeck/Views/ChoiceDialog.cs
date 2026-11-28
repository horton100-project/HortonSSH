using System.Windows;
using System.Windows.Controls;
using SshDeck.Services;

namespace SshDeck.Views;

/// <summary>A message with a few checkboxes (used by export / import).</summary>
public sealed class ChoiceDialog : Window
{
    readonly List<CheckBox> _boxes = new();

    ChoiceDialog(string title, string text, (string Label, bool Enabled, bool Checked)[] options)
    {
        Title = title;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var sp = new StackPanel { Margin = new Thickness(14) };
        sp.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });

        var ok = new Button { Content = Loc.T("Btn_OK"), IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 3, 8, 3) };
        void Update() => ok.IsEnabled = _boxes.Any(b => b.IsChecked == true);

        foreach (var (label, enabled, isChecked) in options)
        {
            var cb = new CheckBox { Content = label, IsEnabled = enabled, IsChecked = enabled && isChecked, Margin = new Thickness(0, 6, 0, 0) };
            cb.Checked += (_, _) => Update();
            cb.Unchecked += (_, _) => Update();
            _boxes.Add(cb);
            sp.Children.Add(cb);
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var cancel = new Button { Content = Loc.T("Btn_Cancel"), IsCancel = true, MinWidth = 80, Padding = new Thickness(8, 3, 8, 3) };
        ok.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        sp.Children.Add(buttons);
        Update();

        Content = sp;
    }

    /// <summary>Returns which boxes were ticked, or null if cancelled.</summary>
    public static bool[]? Ask(Window? owner, string title, string text, params (string Label, bool Enabled)[] options) =>
        AskEx(owner, title, text, options.Select(o => (o.Label, o.Enabled, true)).ToArray());

    /// <summary>Like Ask, but each option also says whether it starts ticked.</summary>
    public static bool[]? AskEx(Window? owner, string title, string text, params (string Label, bool Enabled, bool Checked)[] options)
    {
        var d = new ChoiceDialog(title, text, options);
        if (owner != null && owner.IsLoaded) d.Owner = owner;
        return d.ShowDialog() == true ? d._boxes.Select(b => b.IsChecked == true).ToArray() : null;
    }
}
