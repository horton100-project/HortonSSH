using System.Windows;
using System.Windows.Controls;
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

        // Where the command shows: session folders first, then single sessions.
        foreach (var g in AppData.SessionGroups())
            ScopeList.Children.Add(new CheckBox
            {
                Content = "📁 " + g, Tag = g, Margin = new Thickness(0, 2, 0, 2),
                IsChecked = entry.ShowForGroups.Contains(g, StringComparer.CurrentCultureIgnoreCase)
            });
        foreach (var s in AppData.Sessions.OrderBy(s => s.Group, StringComparer.CurrentCultureIgnoreCase)
                                          .ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase))
            ScopeList.Children.Add(new CheckBox
            {
                Content = (s.IsSerial ? "🔌 " : "🖥 ") + s.Name + (s.Group.Length > 0 ? $"   ({s.Group})" : ""),
                Tag = s.Id, Margin = new Thickness(0, 2, 0, 2),
                IsChecked = entry.ShowForSessions.Contains(s.Id)
            });
        ScopeAll.IsChecked = !entry.IsScoped;
        ScopeSome.IsChecked = entry.IsScoped;
        UpdateScope();
        Loaded += (_, _) => (string.IsNullOrEmpty(entry.Command) ? CommandBox : TitleBox).Focus();
    }

    void Scope_Changed(object sender, RoutedEventArgs e) => UpdateScope();

    void UpdateScope()
    {
        if (ScopeList == null) return; // during InitializeComponent
        ScopeList.IsEnabled = ScopeSome.IsChecked == true;
        ScopeList.Opacity = ScopeList.IsEnabled ? 1 : 0.5;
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

        var ticked = ScopeList.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).ToList();
        if (ScopeSome.IsChecked == true && ticked.Count == 0)
        {
            MessageBox.Show(this, Loc.T("Cmd_ErrScope"), Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        bool some = ScopeSome.IsChecked == true;
        Result.ShowForGroups = some ? ticked.Select(c => c.Tag).OfType<string>().ToList() : new();
        Result.ShowForSessions = some ? ticked.Select(c => c.Tag).OfType<Guid>().ToList() : new();
        DialogResult = true;
    }
}
