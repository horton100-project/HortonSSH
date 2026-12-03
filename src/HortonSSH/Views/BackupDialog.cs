using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using HortonSSH.Services;

namespace HortonSSH.Views;

/// <summary>Backup settings: on/off, frequency, folder, how many to keep; backup now; restore.</summary>
public sealed class BackupDialog : Window
{
    sealed record Choice(string Value, string Name) { public override string ToString() => Name; }

    readonly CheckBox _enabled = new() { Margin = new Thickness(0, 0, 0, 10) };
    readonly ComboBox _interval = new() { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 8) };
    readonly TextBox _folder = new() { IsReadOnly = true };
    readonly TextBox _keep = new() { Width = 70, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
    readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(0, 4, 0, 0) };
    string _folderValue;

    /// <summary>True when a restore was chosen: the app restarts to apply it.</summary>
    public bool RestartRequested { get; private set; }

    public BackupDialog()
    {
        var st = AppData.Settings;
        _folderValue = st.BackupFolder;
        Title = Loc.T("Bk_Title");
        Width = 600;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var sp = new StackPanel { Margin = new Thickness(16) };
        sp.Children.Add(new TextBlock { Text = Loc.T("Bk_Help"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });

        _enabled.Content = Loc.T("Bk_Enabled");
        _enabled.IsChecked = st.BackupEnabled;
        sp.Children.Add(_enabled);

        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto") };
        void Row(int r, string key, Control el)
        {
            var l = new TextBlock { Text = Loc.T(key), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 8) };
            Grid.SetRow(l, r); Grid.SetRow(el, r); Grid.SetColumn(el, 1);
            g.Children.Add(l); g.Children.Add(el);
        }

        var intervals = Backup.Intervals.Select(i => new Choice(i.Id, Loc.T(i.Key))).ToList();
        _interval.ItemsSource = intervals;
        _interval.SelectedIndex = Math.Max(0, intervals.FindIndex(c => c.Value == st.BackupInterval));
        Row(0, "Bk_Interval", _interval);

        var folderRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var def = new Button { Content = Loc.T("Bk_Default"), Margin = new Thickness(6, 0, 0, 0) };
        var browse = new Button { Content = Loc.T("Key_Browse"), Margin = new Thickness(6, 0, 0, 0) };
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
        void Act(string key, Action a)
        {
            var b = new Button { Content = Loc.T(key), Margin = new Thickness(0, 0, 6, 6) };
            b.Click += (_, _) => a();
            actions.Children.Add(b);
        }
        Act("Bk_Now", () => _ = BackupNow());
        Act("Bk_Restore", () => _ = Restore());
        Act("Bk_OpenFolder", () =>
        {
            try
            {
                Directory.CreateDirectory(EffectiveFolder);
                Process.Start(new ProcessStartInfo(EffectiveFolder) { UseShellExecute = true });
            }
            catch { }
        });
        sp.Children.Add(actions);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 10, 0, 0) };
        var ok = new Button { Content = Loc.T("Btn_OK"), IsDefault = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        var cancel = new Button { Content = Loc.T("Btn_Cancel"), IsCancel = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        ok.Click += async (_, _) => { if (await Apply()) Close(); };
        cancel.Click += (_, _) => Close();
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        sp.Children.Add(buttons);

        browse.Click += async (_, _) =>
        {
            var f = await Dialogs.PickFolder(Loc.T("Bk_Folder"), this);
            if (f != null) { _folderValue = f; UpdateInfo(); }
        };
        def.Click += (_, _) => { _folderValue = ""; UpdateInfo(); };
        _enabled.IsCheckedChanged += (_, _) => UpdateInfo();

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
    async Task<bool> Apply()
    {
        if (!int.TryParse((_keep.Text ?? "").Trim(), out var keep) || keep < 1 || keep > 100)
        {
            await Dialogs.Message(Title ?? "", Loc.T("Bk_ErrKeep"), this);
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

    async Task BackupNow()
    {
        if (!await Apply()) return;
        try
        {
            var zip = Backup.RunNow(force: true);
            UpdateInfo();
            await Dialogs.Message(Title ?? "", Loc.T("Bk_Done", zip ?? ""), this);
        }
        catch (Exception ex)
        {
            await Dialogs.Message(Title ?? "", ex.Message, this);
        }
    }

    async Task Restore()
    {
        var start = Directory.Exists(EffectiveFolder) ? EffectiveFolder : Storage.DataDir;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.T("Bk_Restore"),
            AllowMultiple = false,
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(start),
            FileTypeFilter = new[] { new FilePickerFileType("Horton SSH backup") { Patterns = new[] { "HortonSSH-backup-*.zip", "SshDeck-backup-*.zip", "*.zip" } } }
        });
        var zip = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (zip == null) return;
        if (!await Dialogs.Confirm(Title ?? "", Loc.T("Bk_RestoreQ", Path.GetFileName(zip)), warning: true, owner: this)) return;
        // Startup commands and tunnels that are not in use now: approved one more time (like an import).
        List<string> risky;
        try { risky = Backup.RiskyIn(zip); }
        catch (Exception ex) { await Dialogs.Message(Title ?? "", Loc.T("Bk_RestoreFailed", ex.Message), this); return; }
        if (risky.Count > 0)
        {
            var list = string.Join("\n", risky.Take(15).Select(x => "• " + (x.Length > 160 ? x[..160] + "…" : x))) + (risky.Count > 15 ? "\n…" : "");
            if (!await Dialogs.Confirm(Title ?? "", Loc.T("Bk_RiskyQ", list), warning: true, owner: this)) return;
        }
        try
        {
            Backup.ScheduleRestore(zip);
        }
        catch (Exception ex)
        {
            await Dialogs.Message(Title ?? "", Loc.T("Bk_RestoreFailed", ex.Message), this);
            return;
        }
        RestartRequested = true;
        Close();
    }

    /// <summary>Returns true if the app should restart (a restore is pending).</summary>
    public static async Task<bool> Open(Window owner)
    {
        var d = new BackupDialog();
        await d.ShowDialog(owner);
        return d.RestartRequested;
    }
}
