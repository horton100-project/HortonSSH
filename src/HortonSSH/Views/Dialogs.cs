using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using HortonSSH.Services;

namespace HortonSSH.Views;

/// <summary>Message boxes and simple questions (Avalonia has no MessageBox). Built in code.</summary>
public static class Dialogs
{
    /// <summary>The main window (owner of the dialogs).</summary>
    public static Window? MainWindow =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

    static Window Make(string title, Control body, params Button[] buttons)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        foreach (var b in buttons) bar.Children.Add(b);
        return new Window
        {
            Title = title,
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel { Margin = new Thickness(18), Spacing = 14, Children = { body, bar } }
        };
    }

    static TextBlock Text(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 };

    static Button Btn(string key, bool isDefault = false, bool isCancel = false) =>
        new() { Content = Loc.T(key), MinWidth = 90, IsDefault = isDefault, IsCancel = isCancel, HorizontalContentAlignment = HorizontalAlignment.Center };

    static async Task Show(Window w, Window? owner)
    {
        owner ??= MainWindow;
        if (owner != null && owner.IsVisible) { await w.ShowDialog(owner); return; }
        var tcs = new TaskCompletionSource();
        w.Closed += (_, _) => tcs.TrySetResult();
        w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        w.Show();
        await tcs.Task;
    }

    public static async Task Message(string title, string text, Window? owner = null)
    {
        var ok = Btn("Btn_OK", isDefault: true, isCancel: true);
        var w = Make(title, Text(text), ok);
        ok.Click += (_, _) => w.Close();
        await Show(w, owner);
    }

    /// <summary>Yes / No. warning: No is the default button.</summary>
    public static async Task<bool> Confirm(string title, string text, bool warning = false, Window? owner = null)
    {
        var yes = Btn("Btn_Yes", isDefault: !warning);
        var no = Btn("Btn_No", isDefault: warning, isCancel: true);
        var w = Make(title, Text(text), yes, no);
        bool result = false;
        yes.Click += (_, _) => { result = true; w.Close(); };
        no.Click += (_, _) => w.Close();
        await Show(w, owner);
        return result;
    }

    /// <summary>Yes / No with a tick box under the text (e.g. "don't ask again"): (Yes pressed, box ticked).</summary>
    public static async Task<(bool Yes, bool Checked)> ConfirmCheck(string title, string text, string checkLabel,
                                                                     bool warning = false, Window? owner = null)
    {
        var yes = Btn("Btn_Yes", isDefault: !warning);
        var no = Btn("Btn_No", isDefault: warning, isCancel: true);
        var box = new CheckBox { Content = new TextBlock { Text = checkLabel, TextWrapping = TextWrapping.Wrap } };
        var body = new StackPanel { Spacing = 10, Children = { Text(text), box } };
        var w = Make(title, body, yes, no);
        bool result = false;
        yes.Click += (_, _) => { result = true; w.Close(); };
        no.Click += (_, _) => w.Close();
        await Show(w, owner);
        return (result, box.IsChecked == true);
    }

    /// <summary>A message with checkboxes (export / import). Returns which were ticked, or null if cancelled.</summary>
    public static async Task<bool[]?> Choices(string title, string text, Window? owner, params (string Label, bool Enabled, bool Checked)[] options)
    {
        var ok = Btn("Btn_OK", isDefault: true);
        var cancel = Btn("Btn_Cancel", isCancel: true);
        var boxes = new List<CheckBox>();
        var body = new StackPanel { Spacing = 6, Children = { Text(text) } };
        void Update() => ok.IsEnabled = boxes.Any(b => b.IsChecked == true);
        foreach (var (label, enabled, isChecked) in options)
        {
            var cb = new CheckBox { Content = label, IsEnabled = enabled, IsChecked = enabled && isChecked };
            cb.IsCheckedChanged += (_, _) => Update();
            boxes.Add(cb);
            body.Children.Add(cb);
        }
        Update();
        var w = Make(title, body, ok, cancel);
        bool[]? result = null;
        ok.Click += (_, _) => { result = boxes.Select(b => b.IsChecked == true).ToArray(); w.Close(); };
        cancel.Click += (_, _) => w.Close();
        await Show(w, owner);
        return result;
    }

    /// <summary>Lets the user choose a folder. Null = cancelled.</summary>
    public static async Task<string?> PickFolder(string title, Window? owner = null)
    {
        owner ??= MainWindow;
        if (owner == null) return null;
        var f = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title });
        return f.Count > 0 ? f[0].TryGetLocalPath() : null;
    }

    /// <summary>Yes / No / Cancel. Null = cancelled.</summary>
    public static async Task<bool?> YesNoCancel(string title, string text, Window? owner = null, bool defaultNo = false)
    {
        var yes = Btn("Btn_Yes", isDefault: !defaultNo);
        var no = Btn("Btn_No", isDefault: defaultNo);
        var cancel = Btn("Btn_Cancel", isCancel: true);
        var w = Make(title, Text(text), yes, no, cancel);
        bool? result = null;
        yes.Click += (_, _) => { result = true; w.Close(); };
        no.Click += (_, _) => { result = false; w.Close(); };
        cancel.Click += (_, _) => w.Close();
        await Show(w, owner);
        return result;
    }

    /// <summary>Asks a text (secret = password). Null = cancelled.</summary>
    public static async Task<string?> Prompt(string title, string text, bool secret = false, string initial = "", Window? owner = null)
    {
        var tb = new TextBox { MinWidth = 360, Text = initial, PasswordChar = secret ? '●' : '\0' };
        var ok = Btn("Btn_OK", isDefault: true);
        var cancel = Btn("Btn_Cancel", isCancel: true);
        var w = Make(title, new StackPanel { Spacing = 8, Children = { Text(text), tb } }, ok, cancel);
        string? result = null;
        ok.Click += (_, _) => { result = tb.Text ?? ""; w.Close(); };
        cancel.Click += (_, _) => w.Close();
        w.Opened += (_, _) => { tb.Focus(); tb.SelectAll(); };
        await Show(w, owner);
        return result;
    }

    /// <summary>Asks a text, with an optional "remember" checkbox. Null = cancelled.</summary>
    public static async Task<(string Value, bool Remember)?> PromptEx(string title, string text, bool secret = false,
        string? rememberLabel = null, string initial = "", Window? owner = null)
    {
        var tb = new TextBox { MinWidth = 360, Text = initial, PasswordChar = secret ? '●' : '\0' };
        var remember = rememberLabel != null ? new CheckBox { Content = rememberLabel } : null;
        var ok = Btn("Btn_OK", isDefault: true);
        var cancel = Btn("Btn_Cancel", isCancel: true);
        var body = new StackPanel { Spacing = 8, Children = { Text(text), tb } };
        if (remember != null) body.Children.Add(remember);
        var w = Make(title, body, ok, cancel);
        (string, bool)? result = null;
        ok.Click += (_, _) => { result = (tb.Text ?? "", remember?.IsChecked == true); w.Close(); };
        cancel.Click += (_, _) => w.Close();
        w.Opened += (_, _) => { tb.Focus(); tb.SelectAll(); };
        await Show(w, owner);
        return result;
    }

    /// <summary>Lets the user choose a file. Null = cancelled.</summary>
    public static async Task<string?> PickFile(string title, Window? owner = null)
    {
        owner ??= MainWindow;
        if (owner == null) return null;
        var files = await owner.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    /// <summary>From a background thread: run a dialog on the UI thread and wait for its answer.</summary>
    public static T OnUi<T>(Func<Task<T>> dialog)
    {
        if (Dispatcher.UIThread.CheckAccess())
            throw new InvalidOperationException("OnUi must not be called on the UI thread");
        var tcs = new TaskCompletionSource<T>();
        Dispatcher.UIThread.Post(async () =>
        {
            try { tcs.SetResult(await dialog()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        return tcs.Task.GetAwaiter().GetResult();
    }
}
