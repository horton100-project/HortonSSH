using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HortonSSH.Models;
using HortonSSH.Services;

namespace HortonSSH.Views;

/// <summary>Edits the port forwards (-L, -D, -R) of one session. One editable row per tunnel.</summary>
public sealed class TunnelsDialog : Window
{
    sealed class Row
    {
        public readonly TextBox Name = new() { Width = 120 };
        public readonly ComboBox Kind = new() { Width = 150 };
        public readonly TextBox Local = new() { Width = 80 };
        public readonly TextBox Host = new() { Width = 150 };
        public readonly TextBox Remote = new() { Width = 80 };
        public readonly Button Remove = new() { Content = "✕", Width = 32, HorizontalContentAlignment = HorizontalAlignment.Center };
        public Control View = null!;
    }

    static readonly int[] ColWidths = { 120, 150, 80, 150, 80, 32 };

    readonly StackPanel _rowsPanel = new() { Spacing = 4 };
    readonly List<Row> _rows = new();
    List<TunnelEntry>? _result;

    public TunnelsDialog() : this("", Array.Empty<TunnelEntry>()) { } // for the XAML previewer

    TunnelsDialog(string sessionName, IEnumerable<TunnelEntry> tunnels)
    {
        Title = Loc.T("Tun_Title", sessionName);
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var sp = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
        sp.Children.Add(new TextBlock { Text = Loc.T("Tun_Help"), TextWrapping = TextWrapping.Wrap, MaxWidth = 700 });

        // column headers
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        string[] heads = { "Tun_ColName", "Tun_ColKind", "Tun_ColLocal", "Tun_ColHost", "Tun_ColRemote", "" };
        for (int i = 0; i < heads.Length; i++)
            head.Children.Add(new TextBlock { Text = heads[i].Length > 0 ? Loc.T(heads[i]) : "", Width = ColWidths[i], FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        sp.Children.Add(head);

        sp.Children.Add(new ScrollViewer { Content = _rowsPanel, MaxHeight = 260, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
        foreach (var t in tunnels) AddRow(t.Name ?? "", t.Kind, t.LocalPort.ToString(),
            t.Kind == TunnelKind.Dynamic ? "" : t.RemoteHost, t.Kind == TunnelKind.Dynamic ? "" : t.RemotePort.ToString());

        var tools = new WrapPanel();
        tools.Children.Add(ToolBtn(Loc.T("Tun_AddVnc"), () => AddPreset("VNC", 5901, 5900)));
        tools.Children.Add(ToolBtn(Loc.T("Tun_AddRdp"), () => AddPreset("RDP", 13389, 3389)));
        tools.Children.Add(ToolBtn(Loc.T("Tun_AddWeb"), () => AddPreset("Web", 8443, 443)));
        tools.Children.Add(ToolBtn(Loc.T("Tun_AddSocks"), () => AddPreset("SOCKS", 7000, 0, dynamic: true)));
        tools.Children.Add(ToolBtn(Loc.T("Tun_AddEmpty"), () => AddRow("", TunnelKind.Local, "", "localhost", "")));
        sp.Children.Add(tools);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        var ok = new Button { Content = Loc.T("Btn_OK"), IsDefault = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        var cancel = new Button { Content = Loc.T("Btn_Cancel"), IsCancel = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        ok.Click += async (_, _) => { if (await TryBuild()) Close(); };
        cancel.Click += (_, _) => Close();
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        sp.Children.Add(buttons);

        Content = sp;
    }

    static string KindName(TunnelKind k) => k switch
    {
        TunnelKind.Dynamic => Loc.T("Tun_KindDynamic"),
        TunnelKind.Remote => Loc.T("Tun_KindRemote"),
        _ => Loc.T("Tun_KindLocal")
    };

    static readonly TunnelKind[] Kinds = { TunnelKind.Local, TunnelKind.Dynamic, TunnelKind.Remote };

    void AddRow(string name, TunnelKind kind, string local, string host, string remote)
    {
        var r = new Row();
        r.Name.Text = name;
        r.Kind.ItemsSource = Kinds.Select(KindName).ToList();
        r.Kind.SelectedIndex = Array.IndexOf(Kinds, kind);
        r.Local.Text = local;
        r.Host.Text = host;
        r.Remote.Text = remote;
        void UpdateDynamic()
        {
            bool dyn = r.Kind.SelectedIndex == 1;
            r.Host.IsEnabled = r.Remote.IsEnabled = !dyn;
        }
        r.Kind.SelectionChanged += (_, _) => UpdateDynamic();
        UpdateDynamic();
        ToolTip.SetTip(r.Remove, Loc.T("Tun_Remove"));
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { r.Name, r.Kind, r.Local, r.Host, r.Remote, r.Remove } };
        r.View = line;
        r.Remove.Click += (_, _) => { _rows.Remove(r); _rowsPanel.Children.Remove(line); };
        _rows.Add(r);
        _rowsPanel.Children.Add(line);
    }

    static Button ToolBtn(string text, Action click)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 6) };
        b.Click += (_, _) => click();
        return b;
    }

    void AddPreset(string name, int local, int remote, bool dynamic = false)
    {
        // first free local port from the suggested one
        var used = _rows.Select(r => int.TryParse(r.Local.Text, out var p) ? p : 0).ToHashSet();
        while (used.Contains(local)) local++;
        AddRow(name, dynamic ? TunnelKind.Dynamic : TunnelKind.Local, local.ToString(), dynamic ? "" : "localhost", remote > 0 ? remote.ToString() : "");
    }

    async Task<bool> TryBuild()
    {
        var list = new List<TunnelEntry>();
        foreach (var r in _rows)
        {
            string name = (r.Name.Text ?? "").Trim(), local = (r.Local.Text ?? "").Trim(),
                   host = (r.Host.Text ?? "").Trim(), remote = (r.Remote.Text ?? "").Trim();
            if (name.Length == 0 && local.Length == 0 && remote.Length == 0) continue;
            var kind = Kinds[Math.Max(0, r.Kind.SelectedIndex)];
            var label = name.Length > 0 ? name : local;
            if (kind == TunnelKind.Dynamic)
            {
                if (!int.TryParse(local, out var dp) || dp < 1 || dp > 65535) { await Warn(Loc.T("Tun_ErrRow", label)); return false; }
                list.Add(new TunnelEntry { Name = name.Length > 0 ? name : null, Kind = TunnelKind.Dynamic, LocalPort = dp });
                continue;
            }
            if (!int.TryParse(local, out var lp) || lp < 1 || lp > 65535 ||
                !int.TryParse(remote, out var rp) || rp < 1 || rp > 65535 || host.Length == 0)
            {
                await Warn(Loc.T("Tun_ErrRow", label));
                return false;
            }
            list.Add(new TunnelEntry { Name = name.Length > 0 ? name : null, Kind = kind, LocalPort = lp, RemoteHost = host, RemotePort = rp });
        }
        // -R ports are on the server, the others on this PC: they cannot clash with each other.
        var dup = list.GroupBy(t => (t.Kind == TunnelKind.Remote, t.LocalPort)).FirstOrDefault(g => g.Count() > 1);
        if (dup != null) { await Warn(Loc.T("Tun_ErrDup", dup.Key.LocalPort)); return false; }
        _result = list;
        return true;
    }

    Task Warn(string text) => Dialogs.Message(Title ?? "", text, this);

    /// <summary>Returns the edited list, or null if cancelled.</summary>
    public static async Task<List<TunnelEntry>?> Ask(Window owner, string sessionName, IEnumerable<TunnelEntry> tunnels)
    {
        var d = new TunnelsDialog(sessionName, tunnels);
        await d.ShowDialog(owner);
        return d._result;
    }
}
