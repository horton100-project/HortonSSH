using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using HortonSSH.Models;
using HortonSSH.Services;

namespace HortonSSH.Views;

/// <summary>The trusted server host keys (like OpenSSH known_hosts): view, copy fingerprint, delete.</summary>
public sealed class KnownHostsDialog : Window
{
    static readonly double[] ColWidths = { 170, 120, 380, 125, 170 };

    readonly ListBox _list = new() { SelectionMode = SelectionMode.Multiple };
    readonly TextBox _filter = new() { Margin = new Thickness(0, 0, 0, 8) };
    readonly TextBlock _count = new() { Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center };
    readonly Button _copy, _del;

    public KnownHostsDialog()
    {
        Title = Loc.T("Kh_Title");
        Width = 1040;
        Height = 540;
        MinWidth = 600;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var root = new DockPanel { Margin = new Thickness(16) };

        var help = new TextBlock { Text = Loc.T("Kh_Help"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(help, Dock.Top);
        root.Children.Add(help);

        ToolTip.SetTip(_filter, Loc.T("Pane_Filter"));
        _filter.TextChanged += (_, _) => Fill();
        DockPanel.SetDock(_filter, Dock.Top);
        root.Children.Add(_filter);

        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 2) };
        string[] heads = { "Kh_ColHost", "Kh_ColType", "Kh_ColFp", "Kh_ColDate", "Kh_ColUsed" };
        for (int i = 0; i < heads.Length; i++)
            head.Children.Add(new TextBlock { Text = Loc.T(heads[i]), Width = ColWidths[i], FontWeight = FontWeight.SemiBold });
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        var buttons = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var close = new Button { Content = Loc.T("Kh_Close"), IsCancel = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Right);
        buttons.Children.Add(close);
        _copy = new Button { Content = Loc.T("Kh_Copy"), Margin = new Thickness(0, 0, 8, 0) };
        _del = new Button { Content = Loc.T("Kh_Delete"), Margin = new Thickness(0, 0, 12, 0) };
        buttons.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { _copy, _del, _count } });
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        root.Children.Add(_list);

        _copy.Click += async (_, _) =>
        {
            var sel = Selected();
            if (sel.Count == 0 || Clipboard is not { } cb) return;
            try { await cb.SetTextAsync(string.Join(Environment.NewLine, sel.Select(k => $"{k.HostPort} {k.KeyType} {k.FingerprintSha256}"))); } catch { }
        };
        _del.Click += (_, _) => _ = Delete();
        _list.KeyDown += (_, e) => { if (e.Key == Key.Delete) { _ = Delete(); e.Handled = true; } };
        _list.SelectionChanged += (_, _) => _copy.IsEnabled = _del.IsEnabled = Selected().Count > 0;
        _copy.IsEnabled = _del.IsEnabled = false;

        Content = root;
        Fill();
        Opened += (_, _) => _filter.Focus();
    }

    List<KnownHost> Selected() =>
        (_list.SelectedItems?.OfType<ListBoxItem>() ?? Enumerable.Empty<ListBoxItem>()).Select(i => i.Tag).OfType<KnownHost>().ToList();

    /// <summary>Saved sessions that connect to this host:port.</summary>
    static string UsedBy(KnownHost k) => string.Join(", ", AppData.Sessions
        .Where(s => !s.IsSerial && $"{s.Host.ToLowerInvariant()}:{s.Port}" == k.HostPort)
        .Select(s => s.Name));

    void Fill()
    {
        var f = (_filter.Text ?? "").Trim();
        _list.Items.Clear();
        int shown = 0;
        foreach (var k in AppData.KnownHosts.OrderBy(k => k.HostPort, StringComparer.OrdinalIgnoreCase))
        {
            var used = UsedBy(k);
            if (f.Length > 0
                && !k.HostPort.Contains(f, StringComparison.OrdinalIgnoreCase)
                && !used.Contains(f, StringComparison.CurrentCultureIgnoreCase)
                && !k.FingerprintSha256.Contains(f, StringComparison.Ordinal))
                continue;
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            string[] cells = { k.HostPort, k.KeyType, k.FingerprintSha256, k.TrustedAt.ToString("yyyy-MM-dd HH:mm"), used };
            for (int c = 0; c < cells.Length; c++)
                sp.Children.Add(new TextBlock { Text = cells[c], Width = ColWidths[c], TextTrimming = TextTrimming.CharacterEllipsis });
            var item = new ListBoxItem { Content = sp, Tag = k, Padding = new Thickness(8, 3) };
            ToolTip.SetTip(item, k.FingerprintSha256);
            _list.Items.Add(item);
            shown++;
        }
        _count.Text = Loc.T("Kh_Count", shown, AppData.KnownHosts.Count);
    }

    async Task Delete()
    {
        var sel = Selected();
        if (sel.Count == 0) return;
        var list = string.Join("\n", sel.Take(10).Select(k => $"• {k.HostPort}  ({k.KeyType})"));
        if (sel.Count > 10) list += "\n" + Loc.T("Sftp_AndMore", sel.Count - 10);
        if (!await Dialogs.Confirm(Title ?? "", Loc.T("Kh_DeleteQ", list), warning: true, owner: this)) return;
        foreach (var k in sel) AppData.KnownHosts.Remove(k);
        AppData.SaveKnownHosts();
        Fill();
    }

    public static Task Open(Window owner) => new KnownHostsDialog().ShowDialog(owner);
}
