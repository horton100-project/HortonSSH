using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using HortonSSH.Models;
using HortonSSH.Services;

namespace HortonSSH.Views;

public partial class CommandDialog : Window
{
    public CommandEntry Result { get; }

    /// <summary>Shows the dialog. Returns the edited copy, or null when cancelled.</summary>
    public static async Task<CommandEntry?> Ask(Window owner, CommandEntry entry)
    {
        var d = new CommandDialog(entry);
        return await d.ShowDialog<bool>(owner) ? d.Result : null;
    }

    public CommandDialog() : this(new CommandEntry()) { } // for the XAML previewer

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
                Content = "📁 " + g, Tag = g, Margin = new Thickness(0, 1),
                IsChecked = entry.ShowForGroups.Contains(g, StringComparer.CurrentCultureIgnoreCase)
            });
        foreach (var s in AppData.Sessions.OrderBy(s => s.Group, StringComparer.CurrentCultureIgnoreCase)
                                          .ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase))
            ScopeList.Children.Add(new CheckBox
            {
                Content = (s.IsSerial ? "🔌 " : "🖥 ") + s.Name + (s.Group.Length > 0 ? $"   ({s.Group})" : ""),
                Tag = s.Id, Margin = new Thickness(0, 1),
                IsChecked = entry.ShowForSessions.Contains(s.Id)
            });
        ScopeAll.IsChecked = !entry.IsScoped;
        ScopeSome.IsChecked = entry.IsScoped;
        ScopeSome.IsCheckedChanged += (_, _) => UpdateScope();
        UpdateScope();
        Opened += (_, _) => (string.IsNullOrEmpty(entry.Command) ? CommandBox : TitleBox).Focus();
    }

    void UpdateScope()
    {
        ScopeList.IsEnabled = ScopeSome.IsChecked == true;
        ScopeList.Opacity = ScopeList.IsEnabled ? 1 : 0.5;
    }

    void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);

    async void Save_Click(object? sender, RoutedEventArgs e)
    {
        var cmd = (CommandBox.Text ?? "").TrimEnd();
        if (cmd.Trim().Length == 0)
        {
            await Dialogs.Message(Title ?? "", Loc.T("Cmd_ErrEmpty"), this);
            return;
        }
        var ticked = ScopeList.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).ToList();
        bool some = ScopeSome.IsChecked == true;
        if (some && ticked.Count == 0)
        {
            await Dialogs.Message(Title ?? "", Loc.T("Cmd_ErrScope"), this);
            return;
        }
        Result.Group = (GroupBox.Text ?? "").Trim();
        Result.Command = cmd;
        var t = (TitleBox.Text ?? "").Trim();
        Result.Title = t.Length > 0 ? t : cmd.Split('\n')[0].Trim();
        Result.Description = string.IsNullOrWhiteSpace(DescBox.Text) ? null : DescBox.Text.Trim();
        Result.ShowForGroups = some ? ticked.Select(c => c.Tag).OfType<string>().ToList() : new();
        Result.ShowForSessions = some ? ticked.Select(c => c.Tag).OfType<Guid>().ToList() : new();
        Close(true);
    }
}
