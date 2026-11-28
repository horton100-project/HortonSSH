using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using SshDeck.Models;
using SshDeck.Services;

namespace SshDeck.Views;

/// <summary>The trusted server host keys (like OpenSSH known_hosts): view, copy fingerprint, delete.</summary>
public sealed class KnownHostsDialog : Window
{
    public sealed class Row
    {
        public KnownHost Entry { get; init; } = null!;
        public string HostPort => Entry.HostPort;
        public string KeyType => Entry.KeyType;
        public string Fingerprint => Entry.FingerprintSha256;
        public string Trusted => Entry.TrustedAt.ToString("yyyy-MM-dd HH:mm");
        public string UsedBy { get; init; } = "";
    }

    readonly ObservableCollection<Row> _rows = new();
    readonly DataGrid _grid;
    readonly TextBox _filter = new() { Padding = new Thickness(3), Margin = new Thickness(0, 0, 0, 8) };
    readonly TextBlock _count = new() { Foreground = System.Windows.Media.Brushes.Gray, VerticalAlignment = VerticalAlignment.Center };

    KnownHostsDialog()
    {
        Title = Loc.T("Kh_Title");
        Width = 900;
        Height = 520;
        MinWidth = 600;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var root = new DockPanel { Margin = new Thickness(14) };

        var help = new TextBlock { Text = Loc.T("Kh_Help"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(help, Dock.Top);
        root.Children.Add(help);

        _filter.SetResourceReference(ToolTipProperty, "Pane_Filter");
        _filter.TextChanged += (_, _) => Fill();
        DockPanel.SetDock(_filter, Dock.Top);
        root.Children.Add(_filter);

        var buttons = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var close = new Button { Content = Loc.T("Kh_Close"), IsCancel = true, MinWidth = 90, Padding = new Thickness(8, 3, 8, 3) };
        DockPanel.SetDock(close, Dock.Right);
        buttons.Children.Add(close);
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        var copy = new Button { Content = Loc.T("Kh_Copy"), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 8, 0) };
        var del = new Button { Content = Loc.T("Kh_Delete"), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 12, 0) };
        left.Children.Add(copy);
        left.Children.Add(del);
        left.Children.Add(_count);
        buttons.Children.Add(left);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        _grid = new DataGrid
        {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            CanUserAddRows = false,
            SelectionMode = DataGridSelectionMode.Extended,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            ItemsSource = _rows
        };
        _grid.Columns.Add(Col("Kh_ColHost", nameof(Row.HostPort), new DataGridLength(170)));
        _grid.Columns.Add(Col("Kh_ColType", nameof(Row.KeyType), new DataGridLength(120)));
        _grid.Columns.Add(Col("Kh_ColFp", nameof(Row.Fingerprint), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(Col("Kh_ColDate", nameof(Row.Trusted), new DataGridLength(120)));
        _grid.Columns.Add(Col("Kh_ColUsed", nameof(Row.UsedBy), new DataGridLength(170)));
        root.Children.Add(_grid);

        copy.Click += (_, _) =>
        {
            var sel = _grid.SelectedItems.OfType<Row>().ToList();
            if (sel.Count == 0) return;
            try { Clipboard.SetText(string.Join(Environment.NewLine, sel.Select(r => $"{r.HostPort} {r.KeyType} {r.Fingerprint}"))); } catch { }
        };
        del.Click += (_, _) => Delete();
        _grid.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Delete) { Delete(); e.Handled = true; } };
        _grid.SelectionChanged += (_, _) => copy.IsEnabled = del.IsEnabled = _grid.SelectedItems.Count > 0;
        copy.IsEnabled = del.IsEnabled = false;

        Content = root;
        Fill();
        Loaded += (_, _) => _filter.Focus();
    }

    static DataGridTextColumn Col(string key, string path, DataGridLength width) =>
        new() { Header = Loc.T(key), Binding = new Binding(path), Width = width };

    /// <summary>Saved sessions that connect to this host:port.</summary>
    static string UsedBy(KnownHost k) => string.Join(", ", AppData.Sessions
        .Where(s => !s.IsSerial && $"{s.Host.ToLowerInvariant()}:{s.Port}" == k.HostPort)
        .Select(s => s.Name));

    void Fill()
    {
        var f = _filter.Text.Trim();
        _rows.Clear();
        foreach (var k in AppData.KnownHosts.OrderBy(k => k.HostPort, StringComparer.OrdinalIgnoreCase))
        {
            var row = new Row { Entry = k, UsedBy = UsedBy(k) };
            if (f.Length == 0
                || row.HostPort.Contains(f, StringComparison.OrdinalIgnoreCase)
                || row.UsedBy.Contains(f, StringComparison.CurrentCultureIgnoreCase)
                || row.Fingerprint.Contains(f, StringComparison.Ordinal))
                _rows.Add(row);
        }
        _count.Text = Loc.T("Kh_Count", _rows.Count, AppData.KnownHosts.Count);
    }

    void Delete()
    {
        var sel = _grid.SelectedItems.OfType<Row>().ToList();
        if (sel.Count == 0) return;
        var list = string.Join("\n", sel.Take(10).Select(r => $"• {r.HostPort}  ({r.KeyType})"));
        if (sel.Count > 10) list += "\n" + Loc.T("Sftp_AndMore", sel.Count - 10);
        if (MessageBox.Show(this, Loc.T("Kh_DeleteQ", list), Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        foreach (var r in sel) AppData.KnownHosts.Remove(r.Entry);
        AppData.SaveKnownHosts();
        Fill();
    }

    public static void Show(Window owner) => new KnownHostsDialog { Owner = owner }.ShowDialog();
}
