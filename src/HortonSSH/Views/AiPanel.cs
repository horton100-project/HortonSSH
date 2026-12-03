using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using HortonSSH.Services;
using HortonSSH.Terminal;

namespace HortonSSH.Views;

/// <summary>
/// The AI assistant next to the terminal (one per tab, the conversation lives only while the tab is open).
/// Safety rules: off until switched on in the settings; only what the user selects or types is sent, after
/// masking and an editable preview; suggested commands are typed at the prompt without Enter, never run;
/// can be switched off per saved connection.
/// </summary>
public sealed class AiPanel : UserControl, IDisposable
{
    readonly TerminalView _term;
    readonly AiMasker _masker = new();
    readonly List<AiMessage> _history = new(); // what was really sent (masked) and answered
    readonly List<AiLogEntry> _log = new();     // for "Save conversation": masked text, times, buttons used
    readonly List<string> _services = new();     // which service / model answered (also in the saved file)
    CancellationTokenSource? _cts;

    readonly StackPanel _chat = new() { Spacing = 8, Margin = new Thickness(0, 0, 6, 0) };
    readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    readonly TextBlock _info = new() { Opacity = 0.7, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly CheckBox _sendSystem = new() { FontSize = 12 };
    readonly TextBox _input = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 56, MaxHeight = 160 };
    readonly Button _sendBtn = new() { MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
    readonly WrapPanel _actions = new();
    readonly StackPanel _work = new() { Spacing = 6 };

    // Preview: what goes out, editable, before every send
    readonly Border _preview = new() { IsVisible = false, Padding = new Thickness(8), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1) };
    readonly TextBox _previewBox = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 260, FontFamily = Mono };
    readonly TextBlock _previewInfo = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Opacity = 0.8 };
    string? _previewSystem;

    // Shown instead of the work area when the assistant cannot be used here
    readonly StackPanel _blocked = new() { Spacing = 10, IsVisible = false, Margin = new Thickness(4, 12) };

    static readonly FontFamily Mono = new("Cascadia Mono, Consolas, DejaVu Sans Mono, Menlo, monospace");
    static readonly IBrush CodeBack = new ImmutableSolidColorBrush(Color.Parse("#22808080"));
    static readonly IBrush UserBack = new ImmutableSolidColorBrush(Color.Parse("#246A93AB"));
    static readonly IBrush PreviewBorder = new ImmutableSolidColorBrush(Color.Parse("#E0A040"));
    static readonly IBrush ErrorBrush = new ImmutableSolidColorBrush(Color.Parse("#E0503F"));

    public AiPanel(TerminalView term)
    {
        _term = term;
        var root = new DockPanel { Margin = new Thickness(0, 0, 4, 0) };

        // Header: title, service, settings, clear, close
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var close = SmallBtn("✕", "Ai_Close", () => _term.ToggleAi());
        var clear = SmallBtn("🗑", "Ai_Clear", Clear);
        var save = SmallBtn("💾", "Ai_SaveLog", () => _ = SaveLog());
        var settings = SmallBtn("⚙", "Ai_Settings", () => _ = OpenSettings());
        foreach (var b in new[] { close, clear, save, settings }) { DockPanel.SetDock(b, Dock.Right); head.Children.Add(b); }
        var title = new TextBlock { Text = Loc.T("Ai_Title"), FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        DockPanel.SetDock(title, Dock.Left);
        head.Children.Add(title);
        head.Children.Add(_info);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        // Bottom: system switch, quick actions, input, send – and the preview above them
        _sendSystem.Content = new TextBlock { Text = Loc.T("Ai_SendSystem"), TextWrapping = TextWrapping.Wrap };
        ToolTip.SetTip(_sendSystem, Loc.T("Ai_SendSystemTip"));
        _sendSystem.IsChecked = Ai.S.SendSystem;
        _sendSystem.Click += (_, _) => { Ai.S.SendSystem = _sendSystem.IsChecked == true; AppData.SaveSettings(); };

        _actions.Children.Add(ActionBtn("Ai_ActExplain", () => _ = FromSelection(explainCommand: false)));
        _actions.Children.Add(ActionBtn("Ai_ActExplainCmd", () => _ = FromSelection(explainCommand: true)));
        _actions.Children.Add(ActionBtn("Ai_ActCommand", () => Prepare(Kind.Command, null)));

        _input.PlaceholderText = Loc.T("Ai_InputHint");
        _input.AddHandler(KeyDownEvent, (_, e) =>
        {
            // Enter sends, Shift+Enter is a new line
            if (e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                e.Handled = true;
                SendOrStop();
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _sendBtn.Click += (_, _) => SendOrStop();
        SetSendLabel();

        var sendRow = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(_sendBtn, Dock.Right);
        sendRow.Children.Add(_sendBtn);
        sendRow.Children.Add(new TextBlock { Text = Loc.T("Ai_NeverRuns"), FontSize = 11, Opacity = 0.6, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });

        // Preview box
        var pvSend = new Button { Content = Loc.T("Ai_PreviewSend"), IsDefault = false };
        var pvCancel = new Button { Content = Loc.T("Btn_Cancel") };
        pvSend.Click += (_, _) => _ = SendPreview();
        pvCancel.Click += (_, _) => { _preview.IsVisible = false; _input.Focus(); };
        var pvButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        pvButtons.Children.Add(pvSend);
        pvButtons.Children.Add(pvCancel);
        var pv = new StackPanel { Spacing = 6 };
        pv.Children.Add(new TextBlock { Text = Loc.T("Ai_PreviewTitle"), FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        pv.Children.Add(_previewBox);
        pv.Children.Add(_previewInfo);
        pv.Children.Add(pvButtons);
        _preview.Child = pv;
        _preview.BorderBrush = PreviewBorder;

        _work.Children.Add(_preview);
        _work.Children.Add(_sendSystem);
        _work.Children.Add(_actions);
        _work.Children.Add(_input);
        _work.Children.Add(sendRow);
        var bottom = new Panel();
        bottom.Children.Add(_work);
        bottom.Children.Add(_blocked);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        _scroll.Content = _chat;
        _scroll.Margin = new Thickness(0, 0, 0, 8);
        root.Children.Add(_scroll);
        Content = root;
        Refresh();
    }

    enum Kind { Explain, ExplainCommand, Command, Free }

    /// <summary>Called when the panel is shown.</summary>
    public void Activate()
    {
        Refresh();
        if (_work.IsVisible) _input.Focus();
    }

    /// <summary>Settings or the connection changed: what can be done here.</summary>
    void Refresh()
    {
        var s = Ai.S;
        _info.Text = Ai.Ready(s) ? Ai.Describe(s) : "";
        _sendSystem.IsChecked = s.SendSystem;
        _blocked.Children.Clear();
        string? why = _term.Session.AiDisabled ? Loc.T("Ai_SessionOff")
            : !s.Enabled ? Loc.T("Ai_Off")
            : s.AcceptedTerms < Ai.TermsVersion ? Loc.T("Ai_TermsNeeded")
            : !Ai.Ready(s) ? Loc.T("Ai_NotSet")
            : null;
        _work.IsVisible = why == null;
        _blocked.IsVisible = why != null;
        if (why == null) return;
        _blocked.Children.Add(new TextBlock { Text = why, TextWrapping = TextWrapping.Wrap });
        if (!_term.Session.AiDisabled)
        {
            var b = new Button { Content = Loc.T("Ai_OpenSettings") };
            b.Click += (_, _) => _ = OpenSettings();
            _blocked.Children.Add(b);
        }
    }

    async Task OpenSettings()
    {
        if (TopLevel.GetTopLevel(this) is Window w) await AiSettingsDialog.Open(w);
        Refresh();
    }

    // ---------- composing ----------

    async Task FromSelection(bool explainCommand)
    {
        var sel = (await _term.GetSelectionAsync()).Trim('\r', '\n');
        if (sel.Length == 0 && explainCommand && (_input.Text ?? "").Trim().Length > 0)
            sel = _input.Text!.Trim(); // "explain this command": a command typed into the box is fine too
        if (sel.Length == 0)
        {
            AddNote(Loc.T(explainCommand ? "Ai_NoSelectionCmd" : "Ai_NoSelection"));
            return;
        }
        if (sel.Length > 20000) sel = sel[^20000..]; // the end of a long output matters most
        Prepare(explainCommand ? Kind.ExplainCommand : Kind.Explain, sel);
    }

    void SendOrStop()
    {
        if (_cts != null) { _cts.Cancel(); return; }
        var text = (_input.Text ?? "").Trim();
        if (text.Length == 0) return;
        Prepare(Kind.Free, null);
    }

    /// <summary>Builds the question, masks it and shows the editable preview.</summary>
    void Prepare(Kind kind, string? selection)
    {
        if (_cts != null) return;
        var note = (_input.Text ?? "").Trim();
        string prompt;
        switch (kind)
        {
            case Kind.Explain:
                prompt = Loc.T("Ai_P_Explain") + "\n```\n" + selection + "\n```" + (note.Length > 0 ? "\n\n" + note : "");
                break;
            case Kind.ExplainCommand:
                prompt = Loc.T("Ai_P_ExplainCmd") + "\n```\n" + selection + "\n```";
                break;
            case Kind.Command:
                if (note.Length == 0) { AddNote(Loc.T("Ai_CommandHint")); _input.Focus(); return; }
                prompt = Loc.T("Ai_P_Command") + "\n" + note;
                break;
            default:
                prompt = note;
                break;
        }
        _ = ShowPreview(prompt);
    }

    async Task ShowPreview(string prompt)
    {
        var s = Ai.S;
        int before = _masker.Count;
        var masked = _masker.Mask(prompt, s, _term.LoginUser, new[] { _term.Session.Host });
        int maskedNow = _masker.Count - before;
        _previewSystem = null;
        if (s.SendSystem && !_term.Session.IsSerial) _previewSystem = await _term.RemoteSystemAsync();

        _previewBox.Text = masked;
        var info = new List<string> { Loc.T("Ai_PreviewTo", Ai.Describe(s)) };
        if (s.SendSystem) info.Add(_previewSystem != null ? Loc.T("Ai_PreviewSystem", _previewSystem) : Loc.T("Ai_PreviewNoSystem"));
        if (maskedNow > 0 || _masker.Count > 0) info.Add(Loc.T("Ai_PreviewMasked", _masker.Count));
        if (_history.Count > 0) info.Add(Loc.T("Ai_PreviewHistory", _history.Count / 2));
        _previewInfo.Text = string.Join("\n", info);
        _preview.IsVisible = true;
        _previewBox.Focus();
    }

    async Task SendPreview()
    {
        var text = (_previewBox.Text ?? "").Trim();
        if (text.Length == 0 || _cts != null) return;
        _preview.IsVisible = false;
        _input.Text = "";
        // Text typed into the preview by hand is masked as well (the same names get the same placeholders).
        text = _masker.Mask(text, Ai.S, _term.LoginUser, new[] { _term.Session.Host });

        AddBubble(text, user: true);
        Log("question", text);
        var service = Ai.Describe(Ai.S);
        if (!_services.Contains(service)) _services.Add(service);
        var answer = new StringBuilder();
        var (bubble, body) = NewAnswerBubble();
        var live = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap };
        body.Children.Add(live);

        var s = Ai.S;
        var key = Secrets.Unprotect(s.ApiKey);
        var messages = _history.Concat(new[] { new AiMessage("user", text) }).ToList();
        _cts = new CancellationTokenSource();
        SetSendLabel();
        try
        {
            await Ai.AskAsync(s, key, Ai.SystemPrompt(s.SendSystem ? _previewSystem : null), messages, piece =>
            {
                lock (answer) answer.Append(piece);
                Dispatcher.UIThread.Post(() =>
                {
                    lock (answer) live.Text = answer.ToString();
                    ScrollDown();
                });
            }, _cts.Token);
            string full;
            lock (answer) full = answer.ToString();
            _history.Add(new AiMessage("user", text));
            _history.Add(new AiMessage("assistant", full));
            Log("answer", full);
            Render(body, _masker.Unmask(full));
        }
        catch (OperationCanceledException)
        {
            string part;
            lock (answer) part = answer.ToString();
            Log("stopped", part);
            Render(body, _masker.Unmask(part));
            body.Children.Add(new TextBlock { Text = Loc.T("Ai_Stopped"), Opacity = 0.6, FontSize = 11.5 });
        }
        catch (AiException ex) { ShowError(body, ex.Message); Log("error", ex.Message); }
        catch (Exception ex) { ShowError(body, ex.Message); Log("error", ex.Message); }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            SetSendLabel();
            ScrollDown();
        }
    }

    void ShowError(StackPanel body, string message)
    {
        body.Children.Clear();
        body.Children.Add(new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = ErrorBrush });
    }

    void SetSendLabel() => _sendBtn.Content = Loc.T(_cts != null ? "Ai_Stop" : "Ai_Send");

    void Clear()
    {
        _cts?.Cancel();
        _history.Clear();
        _log.Clear();
        _services.Clear();
        _chat.Children.Clear();
        _preview.IsVisible = false;
    }

    // ---------- chat view ----------

    void AddNote(string text)
    {
        _chat.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.7, FontStyle = FontStyle.Italic });
        ScrollDown();
    }

    void AddBubble(string text, bool user)
    {
        var content = new StackPanel { Spacing = 4 };
        RenderReadOnly(content, text); // the selected output as a code block, not with ``` marks
        _chat.Children.Add(new Border
        {
            Background = user ? UserBack : null,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 6),
            Margin = new Thickness(user ? 24 : 0, 0, 0, 0),
            Child = content
        });
        ScrollDown();
    }

    (Border, StackPanel) NewAnswerBubble()
    {
        var body = new StackPanel { Spacing = 6 };
        var b = new Border { Padding = new Thickness(2, 2), Child = body };
        _chat.Children.Add(b);
        ScrollDown();
        return (b, body);
    }

    static readonly Regex Fence = new(@"```[^\n]*\n([\s\S]*?)```", RegexOptions.Compiled);

    /// <summary>Text and code blocks; every code block gets "Type into the terminal" and "Copy".</summary>
    void Render(StackPanel body, string text)
    {
        body.Children.Clear();
        int pos = 0;
        foreach (Match m in Fence.Matches(text))
        {
            AddText(body, text[pos..m.Index]);
            AddCode(body, m.Groups[1].Value.TrimEnd('\n', '\r'));
            pos = m.Index + m.Length;
        }
        AddText(body, text[pos..]);
    }

    /// <summary>
    /// The little Markdown the answers use: "# heading" lines bold, "- item" as bullets, **bold** and
    /// `code` marks removed. Paragraphs stay together so text can be selected across lines.
    /// </summary>
    public static void AddText(StackPanel body, string t)
    {
        t = t.Replace("\r\n", "\n").Trim('\n', '\r', ' ');
        if (t.Length == 0) return;
        var para = new StringBuilder();
        void Flush()
        {
            var p = para.ToString().Trim('\n');
            para.Clear();
            if (p.Length > 0) body.Children.Add(new SelectableTextBlock { Text = p, TextWrapping = TextWrapping.Wrap });
        }
        foreach (var raw in t.Split('\n'))
        {
            var line = Inline(raw);
            var h = Heading.Match(line);
            if (h.Success)
            {
                Flush();
                body.Children.Add(new SelectableTextBlock
                {
                    Text = h.Groups[2].Value.Trim(), FontWeight = FontWeight.SemiBold,
                    FontSize = h.Groups[1].Length <= 2 ? 15 : 13.5, TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 4, 0, 0)
                });
                continue;
            }
            if (Rule.IsMatch(line)) { Flush(); continue; }
            var b = Bullet.Match(line);
            if (b.Success) line = b.Groups[1].Value + "• " + b.Groups[2].Value;
            para.Append(line).Append('\n');
        }
        Flush();
    }

    static readonly Regex Heading = new(@"^\s{0,3}(#{1,6})\s+(.*)$", RegexOptions.Compiled);
    static readonly Regex Bullet = new(@"^(\s*)[-*+]\s+(.*)$", RegexOptions.Compiled);
    static readonly Regex Rule = new(@"^\s*([-*_])(\s*\1){2,}\s*$", RegexOptions.Compiled);
    static string Inline(string s) => s.Replace("**", "").Replace("__", "").Replace("`", "");

    /// <summary>For the saved-conversation viewer: text and code blocks, without buttons.</summary>
    public static void RenderReadOnly(StackPanel body, string text)
    {
        int pos = 0;
        foreach (Match m in Fence.Matches(text))
        {
            AddText(body, text[pos..m.Index]);
            var code = m.Groups[1].Value.TrimEnd('\n', '\r');
            if (code.Trim().Length > 0)
                body.Children.Add(new Border
                {
                    Background = CodeBack, CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 6),
                    Child = new SelectableTextBlock { Text = code, FontFamily = Mono, FontSize = 12.5, TextWrapping = TextWrapping.Wrap }
                });
            pos = m.Index + m.Length;
        }
        AddText(body, text[pos..]);
    }

    void AddCode(StackPanel body, string code)
    {
        if (code.Trim().Length == 0) return;
        var box = new StackPanel { Spacing = 4 };
        box.Children.Add(new SelectableTextBlock { Text = code, FontFamily = Mono, FontSize = 12.5, TextWrapping = TextWrapping.Wrap });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var insert = new Button { Content = Loc.T("Ai_Insert"), FontSize = 12, Padding = new Thickness(8, 2) };
        ToolTip.SetTip(insert, Loc.T("Ai_InsertTip"));
        insert.Click += (_, _) => { Log("insert", Remask(code)); _ = _term.InsertCommandAsync(code); };
        var copy = new Button { Content = Loc.T("Ai_Copy"), FontSize = 12, Padding = new Thickness(8, 2) };
        copy.Click += async (_, _) =>
        {
            Log("copy", Remask(code));
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } cb) try { await cb.SetTextAsync(code); } catch { }
        };
        row.Children.Add(insert);
        row.Children.Add(copy);
        box.Children.Add(row);
        body.Children.Add(new Border { Background = CodeBack, CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 6), Child = box });
    }

    void Log(string kind, string text) => _log.Add(new AiLogEntry { Time = DateTime.Now, Kind = kind, Text = text });

    /// <summary>The shown command has the real names back: in the saved file only the masked form may be.</summary>
    string Remask(string code) => _masker.Mask(code, Ai.S, _term.LoginUser, new[] { _term.Session.Host });

    async Task SaveLog()
    {
        if (_log.Count == 0) { AddNote(Loc.T("Ai_NothingToSave")); return; }
        if (TopLevel.GetTopLevel(this) is not Window w) return;
        var log = new AiLog
        {
            Session = _term.Session.Name,
            Service = string.Join(", ", _services),
            App = "Horton SSH " + Updater.Current,
            Entries = _log.ToList()
        };
        if (await AiLogViewer.SaveAsync(w, log)) AddNote(Loc.T("Ai_LogSavedNote"));
    }

    void ScrollDown() => Dispatcher.UIThread.Post(() => _scroll.ScrollToEnd(), DispatcherPriority.Background);

    static Button SmallBtn(string text, string tipKey, Action click)
    {
        var b = new Button { Content = text, MinWidth = 32, Margin = new Thickness(4, 0, 0, 0), HorizontalContentAlignment = HorizontalAlignment.Center };
        ToolTip.SetTip(b, Loc.T(tipKey));
        b.Click += (_, _) => click();
        return b;
    }

    static Button ActionBtn(string key, Action click)
    {
        var b = new Button { Content = Loc.T(key), FontSize = 12, Padding = new Thickness(8, 3), Margin = new Thickness(0, 0, 6, 4) };
        b.Click += (_, _) => click();
        return b;
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _history.Clear();
    }
}
