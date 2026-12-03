using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Platform.Storage;
using HortonSSH.Services;

namespace HortonSSH.Views;

/// <summary>Saving an AI conversation (password, file) and showing a saved one, read-only.</summary>
public static class AiLogViewer
{
    static readonly FontFamily Mono = new("Cascadia Mono, Consolas, DejaVu Sans Mono, Menlo, monospace");
    static readonly IBrush UserBack = new ImmutableSolidColorBrush(Color.Parse("#246A93AB"));
    static readonly IBrush ActionBack = new ImmutableSolidColorBrush(Color.Parse("#2440A050"));
    static readonly IBrush ErrorBrush = new ImmutableSolidColorBrush(Color.Parse("#E0503F"));

    static FilePickerFileType FileType => new(Loc.T("AiLog_FileType")) { Patterns = new[] { "*." + AiLog.Extension } };

    /// <summary>Asks a new password (twice) and a file name, then saves. True when saved.</summary>
    public static async Task<bool> SaveAsync(Window owner, AiLog log)
    {
        string? pw;
        while (true)
        {
            pw = await Dialogs.Prompt(Loc.T("AiLog_SaveTitle"), Loc.T("AiLog_Pw"), secret: true, owner: owner);
            if (pw == null) return false;
            if (pw.Length < 8) { await Dialogs.Message(Loc.T("AiLog_SaveTitle"), Loc.T("Exp_SecretShort"), owner); continue; }
            var again = await Dialogs.Prompt(Loc.T("AiLog_SaveTitle"), Loc.T("Exp_SecretPw2"), secret: true, owner: owner);
            if (again == null) return false;
            if (again == pw) break;
            await Dialogs.Message(Loc.T("AiLog_SaveTitle"), Loc.T("Exp_SecretMismatch"), owner);
        }

        var safeName = string.Concat(log.Session.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_'));
        var f = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Loc.T("AiLog_SaveTitle"),
            SuggestedFileName = $"AI-{safeName}-{DateTime.Now:yyyy-MM-dd_HHmm}.{AiLog.Extension}",
            DefaultExtension = AiLog.Extension,
            ShowOverwritePrompt = true,
            FileTypeChoices = new[] { FileType }
        });
        var path = f?.TryGetLocalPath();
        if (path == null) return false;
        try
        {
            log.Saved = DateTime.Now;
            await Task.Run(() => log.Save(path, pw)); // key derivation takes a moment
            await Dialogs.Message(Loc.T("AiLog_SaveTitle"), Loc.T("AiLog_Saved", path), owner);
            return true;
        }
        catch (Exception ex)
        {
            await Dialogs.Message(Loc.T("AiLog_SaveTitle"), ex.Message, owner);
            return false;
        }
    }

    /// <summary>File > Open saved AI conversation…</summary>
    public static async Task OpenAsync(Window owner)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.T("AiLog_OpenTitle"),
            AllowMultiple = false,
            FileTypeFilter = new[] { FileType }
        });
        var path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (path == null) return;
        if (!AiLog.IsLogFile(path))
        {
            await Dialogs.Message(Loc.T("AiLog_OpenTitle"), Loc.T("AiLog_NotOurs"), owner);
            return;
        }
        while (true)
        {
            var pw = await Dialogs.Prompt(Loc.T("AiLog_OpenTitle"), Loc.T("AiLog_PwOpen"), secret: true, owner: owner);
            if (pw == null) return;
            AiLog? log;
            try { log = await Task.Run(() => AiLog.Load(path, pw)); }
            catch (Exception ex) { await Dialogs.Message(Loc.T("AiLog_OpenTitle"), ex.Message, owner); return; }
            if (log == null)
            {
                await Dialogs.Message(Loc.T("AiLog_OpenTitle"), Loc.T("AiLog_BadPw"), owner);
                continue;
            }
            await Show(owner, log, System.IO.Path.GetFileName(path));
            return;
        }
    }

    static async Task Show(Window owner, AiLog log, string fileName)
    {
        var list = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 8, 0) };
        foreach (var e in log.Entries)
        {
            var time = new TextBlock { Text = e.Time.ToString("yyyy-MM-dd HH:mm:ss") + "  ·  " + Loc.T("AiLog_K_" + e.Kind), FontSize = 11.5, Opacity = 0.7 };
            var box = new StackPanel { Spacing = 4 };
            box.Children.Add(time);
            if (e.Kind is "question" or "answer" or "stopped")
                AiPanel.RenderReadOnly(box, e.Text); // headings, lists and code blocks like in the panel
            else
            {
                var text = new SelectableTextBlock { Text = e.Text, TextWrapping = TextWrapping.Wrap };
                if (e.Kind is "insert" or "copy") text.FontFamily = Mono;
                if (e.Kind == "error") text.Foreground = ErrorBrush;
                box.Children.Add(text);
            }
            list.Children.Add(new Border
            {
                Background = e.Kind == "question" ? UserBack : e.Kind is "insert" or "copy" ? ActionBack : null,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 6),
                Child = box
            });
        }

        var head = new SelectableTextBlock
        {
            Text = Loc.T("AiLog_Head", log.Session, log.Service, log.Saved.ToString("yyyy-MM-dd HH:mm"), log.App),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4)
        };
        var note = new TextBlock { Text = Loc.T("AiLog_ReadOnly"), FontSize = 11.5, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        var close = new Button { Content = Loc.T("Ai_Close"), IsCancel = true, IsDefault = true, MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };

        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(note, Dock.Top);
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(note);
        root.Children.Add(close);
        root.Children.Add(new ScrollViewer { Content = list });

        var w = new Window
        {
            Title = Loc.T("AiLog_ViewTitle", fileName),
            Width = 760, Height = 640,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = root
        };
        close.Click += (_, _) => w.Close();
        await w.ShowDialog(owner);
    }
}
