using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SshDeck.Services;

namespace SshDeck.Views;

/// <summary>Backup settings: on/off, frequency, folder, how many to keep; backup now; restore.</summary>
public sealed class BackupDialog : Window
{
    sealed record Choice(string Value, string Name);

    readonly CheckBox _enabled = new() { Margin = new Thickness(0, 0, 0, 10) };
    readonly ComboBox _interval = new() { DisplayMemberPath = "Name", Margin = new Thickness(0, 0, 0, 8) };
    readonly TextBox _folder = new() { IsReadOnly = true, Padding = new Thickness(3) };
    readonly TextBox _keep = new() { Width = 60, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(3), Margin = new Thickness(0, 0, 0, 8) };
    readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, Foreground = System.Windows.Media.Brushes.Gray, Margin = new Thickness(0, 4, 0, 0) };
    string _folderValue;

    BackupDialog()
    {
        var st = AppData.Settings;
        _folderValue = st.BackupFolder;
        Title = Loc.T("Bk_Title");
        Width = 560;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var sp = new StackPanel { Margin = new Thickness(14) };
        sp.Children.Add(new TextBlock { Text = Loc.T("Bk_Help"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });

        _enabled.Content = Loc.T("Bk_Enabled");
        _enabled.IsChecked = st.BackupEnabled;
        sp.Children.Add(_enabled);

        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < 3; i++) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        void Row(int r, string key, UIElement el)
        {
            var l = new TextBlock { Text = Loc.T(key), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 8) };
            Grid.SetRow(l, r); Grid.SetRow(el, r); Grid.SetColumn(el, 1);
            g.Children.Add(l); g.Children.Add(el);
        }

        var intervals = Backup.Intervals.Select(i => new Choice(i.Id, Loc.T(i.Key))).ToList();
        _interval.ItemsSource = intervals;
        _interval.SelectedIndex = Math.Max(0, intervals.FindIndex(c => c.Value == st.BackupInterval));
        Row(0, "Bk_Interval", _interval);

        var folderRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var def = new Button { Content = Loc.T("Bk_Default"), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(6, 0, 0, 0) };
        var browse = new Button { Content = Loc.T("Key_Browse"), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(6, 0, 0, 0) };
        DockPanel.SetDock(def, Dock.Right);
        DockPanel.SetDock(browse, Dock.Right);
        folderRow.Children.Add(def);
        folderRow.Children.Add(browse);
        folderRow.Children.Add(_folder);
        Row(1, "Bk_Folder", folderRow);

        _keep.Text = st.BackupKeep.ToString();
        Row(2, "Bk_Keep", _keep);
        sp.Children.Add(g);

        sp.Children.Add(_info);

        var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        Button Act(string key, Action a)
        {
            var b = new Button { Content = Loc.T(key), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 6) };
            b.Click += (_, _) => a();
            actions.Children.Add(b);
            return b;
        }
        Act("Bk_Now", BackupNow);
        Act("Bk_Restore", Restore);
        Act("Bk_OpenFolder", () =>
        {
            Directory.CreateDirectory(EffectiveFolder);
            Process.Start(new ProcessStartInfo("explorer.exe", EffectiveFolder) { UseShellExecute = true });
        });
        sp.Children.Add(actions);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var ok = new Button { Content = Loc.T("Btn_OK"), IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 3, 8, 3) };
        var cancel = new Button { Content = Loc.T("Btn_Cancel"), IsCancel = true, MinWidth = 80, Padding = new Thickness(8, 3, 8, 3) };
        ok.Click += (_, _) => { if (Apply()) DialogResult = true; };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        sp.Children.Add(buttons);

        browse.Click += (_, _) =>
        {
            var d = new OpenFolderDialog { Title = Loc.T("Bk_Folder"), InitialDirectory = EffectiveFolder };
            if (d.ShowDialog(this) == true) { _folderValue = d.FolderName; UpdateInfo(); }
        };
        def.Click += (_, _) => { _folderValue = ""; UpdateInfo(); };
        _enabled.Checked += (_, _) => UpdateInfo();
        _enabled.Unchecked += (_, _) => UpdateInfo();

        Content = sp;
        UpdateInfo();
    }

    string EffectiveFolder => string.IsNullOrWhiteSpace(_folderValue) ? Backup.DefaultFolder : Environment.ExpandEnvironmentVariables(_folderValue);

    void UpdateInfo()
    {
        _folder.Text = EffectiveFolder + (string.IsNullOrWhiteSpace(_folderValue) ? "  (" + Loc.T("Bk_DefaultShort") + ")" : "");
        _interval.IsEnabled = _keep.IsEnabled = _enabled.IsChecked == true;
        var last = AppData.Settings.LastBackupAt;
        _info.Text = Loc.T("Bk_Info", last?.ToString("yyyy-MM-dd HH:mm") ?? "–", Backup.List(EffectiveFolder).Count);
    }

    /// <summary>Validates and stores the dialog's values in the settings.</summary>
    bool Apply()
    {
        if (!int.TryParse(_keep.Text.Trim(), out var keep) || keep < 1 || keep > 100)
        {
            MessageBox.Show(this, Loc.T("Bk_ErrKeep"), Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            _keep.Focus();
            return false;
        }
        var st = AppData.Settings;
        st.BackupEnabled = _enabled.IsChecked == true;
        st.BackupInterval = (_interval.SelectedItem as Choice)?.Value ?? "change";
        st.BackupKeep = keep;
        st.BackupFolder = _folderValue;
        st.BackupFolderAsked = true;
        AppData.SaveSettings();
        return true;
    }

    void BackupNow()
    {
        if (!Apply()) return;
        try
        {
            var zip = Backup.RunNow(force: true);
            UpdateInfo();
            MessageBox.Show(this, Loc.T("Bk_Done", zip ?? ""), Title, MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    void Restore()
    {
        var d = new OpenFileDialog
        {
            Title = Loc.T("Bk_Restore"),
            Filter = "Horton SSH backup (*.zip)|HortonSSH-backup-*.zip;SshDeck-backup-*.zip|*.zip|*.zip",
            InitialDirectory = Directory.Exists(EffectiveFolder) ? EffectiveFolder : Storage.DataDir
        };
        if (d.ShowDialog(this) != true) return;
        if (MessageBox.Show(this, Loc.T("Bk_RestoreQ", Path.GetFileName(d.FileName)), Title,
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        try
        {
            Backup.ScheduleRestore(d.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.T("Bk_RestoreFailed", ex.Message), Title, MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        DialogResult = true;
        RestartRequested = true;
    }

    public bool RestartRequested { get; private set; }

    /// <summary>Returns true if the app should restart (a restore is pending).</summary>
    public static bool Show(Window owner)
    {
        var d = new BackupDialog { Owner = owner };
        d.ShowDialog();
        return d.RestartRequested;
    }
}
