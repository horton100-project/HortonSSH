using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HortonSSH.Services;

namespace HortonSSH.Views;

/// <summary>
/// Permissions of remote files and folders (chmod over SFTP): read / write / execute for the owner, the group
/// and others, as tick boxes and as the usual number (755). With folders the change can go into everything
/// inside them too, with separate settings for folders and files (e.g. folders 755, files 644).
/// </summary>
public sealed class PermissionsDialog : Window
{
    /// <summary>The choice: mode for folders and for files (9 bits each), and whether it goes into the folders' content.</summary>
    public sealed record Choice(int DirMode, int FileMode, bool Recursive);

    /// <summary>A 3 x 3 grid of tick boxes plus the number; both kept in step.</summary>
    sealed class ModeEditor
    {
        readonly CheckBox[] _boxes = new CheckBox[9];
        readonly TextBox _number = new() { Width = 70, MaxLength = 3, HorizontalContentAlignment = HorizontalAlignment.Center };
        bool _updating;
        public Control View { get; }
        public int Value { get; private set; }

        public ModeEditor(string title, int value)
        {
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,70,70,70"),
                RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"),
                Margin = new Thickness(0, 4, 0, 6)
            };
            string[] cols = { "Perm_Read", "Perm_Write", "Perm_Exec" };
            string[] rows = { "Perm_Owner", "Perm_Group", "Perm_Others" };
            for (int c = 0; c < 3; c++)
            {
                var h = new TextBlock { Text = Loc.T(cols[c]), HorizontalAlignment = HorizontalAlignment.Center, Foreground = Brushes.Gray, FontSize = 12 };
                Grid.SetColumn(h, c + 1);
                grid.Children.Add(h);
            }
            for (int r = 0; r < 3; r++)
            {
                var label = new TextBlock { Text = Loc.T(rows[r]), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                Grid.SetRow(label, r + 1);
                grid.Children.Add(label);
                for (int c = 0; c < 3; c++)
                {
                    var cb = new CheckBox { HorizontalAlignment = HorizontalAlignment.Center };
                    cb.IsCheckedChanged += (_, _) => FromBoxes();
                    _boxes[r * 3 + c] = cb;
                    Grid.SetRow(cb, r + 1);
                    Grid.SetColumn(cb, c + 1);
                    grid.Children.Add(cb);
                }
            }
            _number.TextChanged += (_, _) => FromNumber();
            var numberRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            numberRow.Children.Add(new TextBlock { Text = Loc.T("Perm_Number"), VerticalAlignment = VerticalAlignment.Center });
            numberRow.Children.Add(_number);

            var panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold });
            panel.Children.Add(grid);
            panel.Children.Add(numberRow);
            View = panel;
            Set(value);
        }

        void Set(int value)
        {
            Value = value & 511;
            _updating = true;
            for (int i = 0; i < 9; i++) _boxes[i].IsChecked = (Value & (256 >> i)) != 0;
            _number.Text = Convert.ToString(Value, 8).PadLeft(3, '0');
            _updating = false;
        }

        void FromBoxes()
        {
            if (_updating) return;
            int v = 0;
            for (int i = 0; i < 9; i++) if (_boxes[i].IsChecked == true) v |= 256 >> i;
            Value = v;
            _updating = true;
            _number.Text = Convert.ToString(v, 8).PadLeft(3, '0');
            _updating = false;
        }

        void FromNumber()
        {
            if (_updating) return;
            var t = (_number.Text ?? "").Trim();
            if (t.Length != 3 || t.Any(ch => ch < '0' || ch > '7')) return; // half typed: the boxes stay
            Value = Convert.ToInt32(t, 8);
            _updating = true;
            for (int i = 0; i < 9; i++) _boxes[i].IsChecked = (Value & (256 >> i)) != 0;
            _updating = false;
        }

        public bool Valid
        {
            get
            {
                var t = (_number.Text ?? "").Trim();
                return t.Length == 3 && t.All(ch => ch >= '0' && ch <= '7');
            }
        }
    }

    Choice? _result;

    PermissionsDialog(string what, int dirMode, int fileMode, bool hasDirs, bool hasFiles)
    {
        Title = Loc.T("Perm_Title");
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var root = new StackPanel { Margin = new Thickness(18), Spacing = 10, MaxWidth = 560 };
        root.Children.Add(new TextBlock { Text = what, TextWrapping = TextWrapping.Wrap });

        var editors = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 28 };
        var dirs = hasDirs ? new ModeEditor(Loc.T("Perm_Dirs"), dirMode) : null;
        var files = new ModeEditor(Loc.T(hasDirs ? "Perm_FilesIn" : "Perm_Files"), fileMode);
        if (dirs != null) editors.Children.Add(dirs.View);
        editors.Children.Add(files.View);
        root.Children.Add(editors);

        CheckBox? recursive = null;
        if (hasDirs)
        {
            var rec = new CheckBox { Content = new TextBlock { Text = Loc.T("Perm_Recursive"), TextWrapping = TextWrapping.Wrap } };
            ToolTip.SetTip(rec, Loc.T("Perm_RecursiveTip"));
            // The files' settings matter for folders only when it goes into them
            files.View.IsVisible = hasFiles;
            rec.IsCheckedChanged += (_, _) => files.View.IsVisible = hasFiles || rec.IsChecked == true;
            root.Children.Add(rec);
            recursive = rec;
        }

        var ok = new Button { Content = Loc.T("Btn_OK"), IsDefault = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        var cancel = new Button { Content = Loc.T("Btn_Cancel"), IsCancel = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        ok.Click += (_, _) =>
        {
            if ((dirs != null && !dirs.Valid) || !files.Valid) return;
            _result = new Choice(dirs?.Value ?? files.Value, files.Value, recursive?.IsChecked == true);
            Close();
        };
        cancel.Click += (_, _) => Close();
        root.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 6, 0, 0), Children = { ok, cancel }
        });
        Content = root;
    }

    /// <summary>Asks for the new permissions. Null = cancelled.</summary>
    public static async Task<Choice?> Ask(Window owner, string what, int dirMode, int fileMode, bool hasDirs, bool hasFiles)
    {
        var d = new PermissionsDialog(what, dirMode, fileMode, hasDirs, hasFiles);
        await d.ShowDialog(owner);
        return d._result;
    }
}
