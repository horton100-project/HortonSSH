using System.Windows;
using SshDeck.Models;
using SshDeck.Services;

namespace SshDeck.Views;

public partial class CommandDialog : Window
{
    public CommandEntry Result { get; }

    public CommandDialog(CommandEntry entry)
    {
        InitializeComponent();
        Result = entry.Clone();
        GroupBox.ItemsSource = AppData.CommandGroups().ToList();
        GroupBox.Text = entry.Group;
        TitleBox.Text = entry.Title;
        CommandBox.Text = entry.Command;
        DescBox.Text = entry.Description ?? "";
        Loaded += (_, _) => (string.IsNullOrEmpty(entry.Command) ? CommandBox : TitleBox).Focus();
    }

    void Save_Click(object sender, RoutedEventArgs e)
    {
        var cmd = CommandBox.Text.TrimEnd();
        if (cmd.Trim().Length == 0)
        {
            MessageBox.Show(this, Loc.T("Cmd_ErrEmpty"), Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Result.Group = GroupBox.Text.Trim();
        Result.Command = cmd;
        var t = TitleBox.Text.Trim();
        Result.Title = t.Length > 0 ? t : cmd.Split('\n')[0].Trim();
        Result.Description = string.IsNullOrWhiteSpace(DescBox.Text) ? null : DescBox.Text.Trim();
        DialogResult = true;
    }
}
