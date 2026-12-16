using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using HortonSSH.Models;
using HortonSSH.Services;

namespace HortonSSH.Views;

/// <summary>
/// The user's own order of the session list: sessions and folders can be dragged (within a folder, between
/// folders, onto a folder, to the end of the list = out of every folder). The order is the order of the saved
/// sessions; folders have their own list (AppSettings.SessionGroupOrder). Off while a filter is used.
/// </summary>
public partial class MainWindow
{
    enum DropPos { None, Before, After, Into, End }

    TreeViewItem? _sessDragItem;     // pressed on (not yet dragging)
    Point _sessDragStart;
    bool _sessDragging;
    TreeViewItem? _sessDropItem;
    DropPos _sessDropPos;

    static readonly IBrush DropBrush = new SolidColorBrush(Color.Parse("#5B8DB0"));
    static readonly IBrush DropFill = new SolidColorBrush(Color.Parse("#405B8DB0"));

    /// <summary>
    /// From 0.5.1 the list is in the user's own order. The first time it is put in name order once
    /// (as it was shown until then), and the folders too.
    /// </summary>
    static void EnsureSessionOrder()
    {
        if (AppData.Settings.SessionOrderCustom) return;
        SortSessionsByName();
        AppData.Settings.SessionOrderCustom = true;
        AppData.SaveSettings();
    }

    static void SortSessionsByName()
    {
        var cmp = StringComparer.CurrentCultureIgnoreCase;
        var sorted = AppData.Sessions.OrderBy(s => s.Name, cmp).ToList();
        AppData.Sessions.Clear();
        AppData.Sessions.AddRange(sorted);
        AppData.Settings.SessionGroupOrder = AppData.SessionGroups().OrderBy(g => g, cmp).ToList();
        AppData.SaveSessions();
    }

    /// <summary>Place of a folder in the list (unknown folders after the known ones, by name).</summary>
    static int GroupRank(string group)
    {
        var i = AppData.Settings.SessionGroupOrder.IndexOf(group);
        return i < 0 ? int.MaxValue : i;
    }

    void SortSessionsByName_Click(object? sender, RoutedEventArgs e)
    {
        SortSessionsByName();
        AppData.SaveSettings();
        RefreshSessions();
    }

    void HookSessionDrag()
    {
        SessionTree.AddHandler(PointerPressedEvent, DragPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        SessionTree.AddHandler(PointerMovedEvent, DragMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        SessionTree.AddHandler(PointerReleasedEvent, DragReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        SessionTree.AddHandler(PointerCaptureLostEvent, (_, _) => EndDrag(), RoutingStrategies.Direct | RoutingStrategies.Bubble, handledEventsToo: true);
    }

    bool CanReorder => (SessionFilter.Text ?? "").Trim().Length == 0 && _kindFilter == "all";

    static bool IsShortcut(TreeViewItem i) => i.Tag is string t && t.StartsWith('\u0001');
    static bool InShortcut(TreeViewItem i) => i.Parent is TreeViewItem p && IsShortcut(p);
    static bool IsFolder(TreeViewItem i) => i.Tag is string && !IsShortcut(i);

    void DragPressed(object? sender, PointerPressedEventArgs e)
    {
        _sessDragItem = null;
        if (!e.GetCurrentPoint(SessionTree).Properties.IsLeftButtonPressed || !CanReorder) return;
        if (ItemOf(e.Source) is not { } item) return;
        // A session (not one in Favorites / Recent) or a folder can be dragged
        if (item.Tag is SessionEntry && !InShortcut(item) || IsFolder(item))
        {
            _sessDragItem = item;
            _sessDragStart = e.GetPosition(SessionTree);
        }
    }

    void DragMoved(object? sender, PointerEventArgs e)
    {
        if (_sessDragItem == null) return;
        var pos = e.GetPosition(SessionTree);
        if (!_sessDragging)
        {
            if (Math.Abs(pos.X - _sessDragStart.X) < 6 && Math.Abs(pos.Y - _sessDragStart.Y) < 6) return;
            if (!e.GetCurrentPoint(SessionTree).Properties.IsLeftButtonPressed) { _sessDragItem = null; return; }
            _sessDragging = true;
            e.Pointer.Capture(SessionTree);
            Cursor = new Cursor(StandardCursorType.DragMove);
        }
        var (target, where) = DropAt(pos);
        ShowDrop(target, where);
        e.Handled = true;
    }

    void DragReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_sessDragging) { _sessDragItem = null; return; }
        var dragged = _sessDragItem;
        var target = _sessDropItem;
        var where = _sessDropPos;
        e.Pointer.Capture(null);
        EndDrag();
        e.Handled = true;
        if (dragged != null && where != DropPos.None) Drop(dragged, target, where);
    }

    void EndDrag()
    {
        ShowDrop(null, DropPos.None);
        _sessDragging = false;
        _sessDragItem = null;
        Cursor = null;
    }

    /// <summary>Where the dragged item would go when let go at this point.</summary>
    (TreeViewItem? Target, DropPos Where) DropAt(Point pos)
    {
        var dragged = _sessDragItem!;
        var hit = SessionTree.InputHitTest(pos) as Visual;
        var item = hit?.FindAncestorOfType<TreeViewItem>(includeSelf: true);
        if (item == null)
        {
            // Below the last row: a session goes to the end, out of its folder
            var last = SessionTree.Items.OfType<TreeViewItem>().LastOrDefault();
            bool below = last != null && pos.Y > last.TranslatePoint(new Point(0, last.Bounds.Height), SessionTree)?.Y - 1;
            return dragged.Tag is SessionEntry && below ? (null, DropPos.End) : (null, DropPos.None);
        }
        if (ReferenceEquals(item, dragged) || IsShortcut(item) || InShortcut(item)) return (null, DropPos.None);

        // Upper or lower half of the row itself (a folder's row, not its children)
        var header = item.Header as Control;
        double y = header != null ? e_Y(header, pos) : 0, h = header?.Bounds.Height ?? 0;
        bool upper = h <= 0 || y < h / 2;

        if (dragged.Tag is SessionEntry)
        {
            if (IsFolder(item))
                return y < h * 0.25 && item.Parent is TreeView ? (item, DropPos.Before) : (item, DropPos.Into);
            return (item, upper ? DropPos.Before : DropPos.After);
        }
        // A folder: before / after another folder (a session in a folder counts as its folder)
        var folder = IsFolder(item) ? item : item.Parent as TreeViewItem;
        if (folder == null || !IsFolder(folder) || ReferenceEquals(folder, dragged)) return (null, DropPos.None);
        if (!ReferenceEquals(folder, item)) upper = false;
        return (folder, upper ? DropPos.Before : DropPos.After);

        double e_Y(Control c, Point p) => SessionTree.TranslatePoint(p, c)?.Y ?? 0;
    }

    void ShowDrop(TreeViewItem? target, DropPos where)
    {
        if (_sessDropItem != null && (!ReferenceEquals(_sessDropItem, target) || _sessDropPos != where))
        {
            _sessDropItem.ClearValue(TreeViewItem.BackgroundProperty);
            _sessDropItem.ClearValue(TreeViewItem.BorderBrushProperty);
            _sessDropItem.ClearValue(TreeViewItem.BorderThicknessProperty);
        }
        _sessDropItem = target;
        _sessDropPos = where;
        if (target == null) return;
        if (where == DropPos.Into) target.Background = DropFill;
        else
        {
            target.BorderBrush = DropBrush;
            target.BorderThickness = where == DropPos.Before ? new Thickness(0, 2, 0, 0) : new Thickness(0, 0, 0, 2);
        }
    }

    void Drop(TreeViewItem dragged, TreeViewItem? target, DropPos where)
    {
        var list = AppData.Sessions;
        if (dragged.Tag is SessionEntry s)
        {
            list.Remove(s);
            switch (where)
            {
                case DropPos.Into when target?.Tag is string g:
                {
                    s.Group = g;
                    var last = list.FindLastIndex(x => x.Group == g);
                    list.Insert(last < 0 ? list.Count : last + 1, s);
                    break;
                }
                case DropPos.Before when target?.Tag is string g: // before a folder (top level): out of folders, just above it
                {
                    s.Group = "";
                    var first = list.FindIndex(x => x.Group == g);
                    list.Insert(first < 0 ? list.Count : first, s);
                    break;
                }
                case DropPos.Before or DropPos.After when target?.Tag is SessionEntry t:
                {
                    s.Group = t.Group;
                    var i = list.IndexOf(t);
                    list.Insert(where == DropPos.Before ? i : i + 1, s);
                    break;
                }
                case DropPos.End:
                    s.Group = "";
                    list.Add(s);
                    break;
                default:
                    list.Add(s);
                    break;
            }
            AppData.SaveSessions();
            RefreshSessions();
            if (AllItems(SessionTree.Items).FirstOrDefault(i => ReferenceEquals(i.Tag, s) && !InShortcut(i)) is { } again)
                SessionTree.SelectedItem = again;
            return;
        }

        if (dragged.Tag is string dg && target?.Tag is string tg)
        {
            // Folders: the current order (as shown), with the dragged one moved
            var order = AppData.SessionGroups().OrderBy(GroupRank).ThenBy(g => g, StringComparer.CurrentCultureIgnoreCase).ToList();
            order.Remove(dg);
            var ti = order.IndexOf(tg);
            if (ti < 0) return;
            order.Insert(where == DropPos.Before ? ti : ti + 1, dg);
            AppData.Settings.SessionGroupOrder = order;
            AppData.SaveSettings();
            RefreshSessions();
        }
    }
}
