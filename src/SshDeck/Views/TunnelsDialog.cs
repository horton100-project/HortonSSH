using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using SshDeck.Models;
using SshDeck.Services;

namespace SshDeck.Views;

/// <summary>Edits the local port forwards of one session.</summary>
public sealed class TunnelsDialog : Window
{
    /// <summary>Editable row (text, so half-typed values do not break the grid).</summary>
    public sealed class Row
    {
        public string Name { get; set; } = "";
        public string Kind { get; set; } = KindLocal;
        public string LocalPort { get; set; } = "";
        public string RemoteHost { get; set; } = "localhost";
        public string RemotePort { get; set; } = "";
    }

    static string KindLocal => Loc.T("Tun_KindLocal");
    static string KindDynamic => Loc.T("Tun_KindDynamic");
    static string KindRemote => Loc.T("Tun_KindRemote");

    readonly ObservableCollection<Row> _rows;
    readonly DataGrid _grid;
    List<TunnelEntry> _result = new();

    TunnelsDialog(string sessionName, IEnumerable<TunnelEntry> tunnels)
    {
        Title = Loc.T("Tun_Title", sessionName);
        Width = 640;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _rows = new ObservableCollection<Row>(tunnels.Select(t => new Row
        {
            Name = t.Name ?? "",
            Kind = t.Kind switch { TunnelKind.Dynamic => KindDynamic, TunnelKind.Remote => KindRemote, _ => KindLocal },
            LocalPort = t.LocalPort.ToString(),
            RemoteHost = t.Kind == TunnelKind.Dynamic ? "" : t.RemoteHost,
            RemotePort = t.Kind == TunnelKind.Dynamic ? "" : t.RemotePort.ToString()
        }));

        var sp = new StackPanel { Margin = new Thickness(14) };
        sp.Children.Add(new TextBlock { Text = Loc.T("Tun_Help"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });

        _grid = new DataGrid
        {
            AutoGenerateColumns = false,
            CanUserAddRows = true,
            CanUserDeleteRows = true,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            ItemsSource = _rows,
            Height = 220
        };
        _grid.Columns.Add(new DataGridTextColumn { Header = Loc.T("Tun_ColName"), Binding = new Binding(nameof(Row.Name)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _grid.Columns.Add(new DataGridComboBoxColumn
        {
            Header = Loc.T("Tun_ColKind"),
            ItemsSource = new[] { KindLocal, KindDynamic, KindRemote },
            SelectedItemBinding = new Binding(nameof(Row.Kind)),
            Width = 135
        });
        _grid.Columns.Add(new DataGridTextColumn { Header = Loc.T("Tun_ColLocal"), Binding = new Binding(nameof(Row.LocalPort)), Width = 90 });
        _grid.Columns.Add(new DataGridTextColumn { Header = Loc.T("Tun_ColHost"), Binding = new Binding(nameof(Row.RemoteHost)), Width = new DataGridLength(1.4, DataGridLengthUnitType.Star) });
        _grid.Columns.Add(new DataGridTextColumn { Header = Loc.T("Tun_ColRemote"), Binding = new Binding(nameof(Row.RemotePort)), Width = 90 });
        sp.Children.Add(_grid);

        var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        tools.Children.Add(ToolBtn(Loc.T("Tun_AddVnc"), () => AddPreset("VNC", 5901, 5900)));
        tools.Children.Add(ToolBtn(Loc.T("Tun_AddRdp"), () => AddPreset("RDP", 13389, 3389)));
        tools.Children.Add(ToolBtn(Loc.T("Tun_AddSocks"), () => AddPreset("SOCKS", 7000, 0, dynamic: true)));
        tools.Children.Add(ToolBtn(Loc.T("Tun_AddEmpty"), () => AddPreset("", 0, 0)));
        tools.Children.Add(ToolBtn(Loc.T("Tun_Remove"), () =>
        {
            _grid.CommitEdit(DataGridEditingUnit.Row, true);
            foreach (var r in _grid.SelectedItems.OfType<Row>().ToList()) _rows.Remove(r);
        }));
        sp.Children.Add(tools);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var ok = new Button { Content = Loc.T("Btn_OK"), IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 3, 8, 3) };
        var cancel = new Button { Content = Loc.T("Btn_Cancel"), IsCancel = true, MinWidth = 80, Padding = new Thickness(8, 3, 8, 3) };
        ok.Click += (_, _) => { if (TryBuild()) DialogResult = true; };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        sp.Children.Add(buttons);

        Content = sp;
    }

    static Button ToolBtn(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 6, 0) };
        b.Click += (_, _) => click();
        return b;
    }

    void AddPreset(string name, int local, int remote, bool dynamic = false)
    {
        _grid.CommitEdit(DataGridEditingUnit.Row, true);
        if (local > 0)
        {
            // first free local port from the suggested one
            var used = _rows.Select(r => int.TryParse(r.LocalPort, out var p) ? p : 0).ToHashSet();
            while (used.Contains(local)) local++;
        }
        var row = new Row
        {
            Name = name,
            Kind = dynamic ? KindDynamic : KindLocal,
            LocalPort = local > 0 ? local.ToString() : "",
            RemoteHost = dynamic ? "" : "localhost",
            RemotePort = remote > 0 ? remote.ToString() : ""
        };
        _rows.Add(row);
        _grid.SelectedItem = row;
        _grid.ScrollIntoView(row);
    }

    bool TryBuild()
    {
        _grid.CommitEdit(DataGridEditingUnit.Row, true);
        var list = new List<TunnelEntry>();
        foreach (var r in _rows)
        {
            bool empty = string.IsNullOrWhiteSpace(r.LocalPort) && string.IsNullOrWhiteSpace(r.RemotePort) && string.IsNullOrWhiteSpace(r.Name);
            if (empty) continue;
            if (r.Kind == KindDynamic)
            {
                if (!int.TryParse(r.LocalPort?.Trim(), out var dp) || dp < 1 || dp > 65535)
                {
                    Warn(Loc.T("Tun_ErrRow", (string.IsNullOrWhiteSpace(r.Name) ? r.LocalPort : r.Name) ?? ""));
                    return false;
                }
                list.Add(new TunnelEntry { Name = string.IsNullOrWhiteSpace(r.Name) ? null : r.Name.Trim(), Kind = TunnelKind.Dynamic, LocalPort = dp });
                continue;
            }
            if (!int.TryParse(r.LocalPort?.Trim(), out var lp) || lp < 1 || lp > 65535 ||
                !int.TryParse(r.RemotePort?.Trim(), out var rp) || rp < 1 || rp > 65535 ||
                string.IsNullOrWhiteSpace(r.RemoteHost))
            {
                Warn(Loc.T("Tun_ErrRow", (string.IsNullOrWhiteSpace(r.Name) ? r.LocalPort : r.Name) ?? ""));
                return false;
            }
            list.Add(new TunnelEntry
            {
                Name = string.IsNullOrWhiteSpace(r.Name) ? null : r.Name.Trim(),
                Kind = r.Kind == KindRemote ? TunnelKind.Remote : TunnelKind.Local,
                LocalPort = lp, RemoteHost = r.RemoteHost.Trim(), RemotePort = rp
            });
        }
        // -R ports are on the server, the others on this PC: they cannot clash with each other.
        var dup = list.GroupBy(t => (t.Kind == TunnelKind.Remote, t.LocalPort)).FirstOrDefault(g => g.Count() > 1);
        if (dup != null) { Warn(Loc.T("Tun_ErrDup", dup.Key.LocalPort)); return false; }
        _result = list;
        return true;
    }

    void Warn(string text) => MessageBox.Show(this, text, Title, MessageBoxButton.OK, MessageBoxImage.Warning);

    /// <summary>Returns the edited list, or null if cancelled.</summary>
    public static List<TunnelEntry>? Ask(Window owner, string sessionName, IEnumerable<TunnelEntry> tunnels)
    {
        var d = new TunnelsDialog(sessionName, tunnels) { Owner = owner };
        return d.ShowDialog() == true ? d._result : null;
    }
}
