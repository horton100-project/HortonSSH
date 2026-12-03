using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using HortonSSH.Services;

namespace HortonSSH.Views;

/// <summary>
/// Tools > AI assistant: on/off, service (Claude or OpenAI-compatible), address, model, API key
/// (into the system password store), masking, and a connection test.
/// </summary>
public static class AiSettingsDialog
{
    static readonly IBrush Warn = new ImmutableSolidColorBrush(Color.Parse("#E0A040"));
    static readonly IBrush Bad = new ImmutableSolidColorBrush(Color.Parse("#E0503F"));
    static readonly IBrush Good = new ImmutableSolidColorBrush(Color.Parse("#3FA34D"));

    public static async Task Open(Window owner)
    {
        var cur = Ai.S;
        // Work on a copy; saved only with "Save"
        var s = new AiSettings
        {
            Enabled = cur.Enabled, Provider = cur.Provider, BaseUrl = cur.BaseUrl, Model = cur.Model,
            ApiKey = cur.ApiKey, MaskSecrets = cur.MaskSecrets, MaskUsers = cur.MaskUsers,
            MaskIps = cur.MaskIps, MaskHosts = cur.MaskHosts, SendSystem = cur.SendSystem,
            AcceptedTerms = cur.AcceptedTerms, AcceptedAt = cur.AcceptedAt
        };
        bool forgetKey = false;

        var enabled = new CheckBox { Content = new TextBlock { Text = Loc.T("Ai_Enable"), TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold }, IsChecked = s.Enabled };
        var about = new TextBlock { Text = Loc.T("Ai_About"), TextWrapping = TextWrapping.Wrap, Opacity = 0.8, FontSize = 12 };

        var rbClaude = new RadioButton { Content = Loc.T("Ai_ProvClaude"), GroupName = "aiprov", IsChecked = Ai.IsAnthropic(s) };
        var rbOpen = new RadioButton { Content = Loc.T("Ai_ProvOpenAi"), GroupName = "aiprov", IsChecked = !Ai.IsAnthropic(s) };
        var provRow = new StackPanel { Spacing = 2 }; // one under the other: the long name does not fit beside
        provRow.Children.Add(rbClaude);
        provRow.Children.Add(rbOpen);

        var url = new TextBox { Text = s.BaseUrl };
        var presets = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var (name, u) in new[] { ("OpenAI", Ai.OpenAiUrl), ("Ollama", "http://localhost:11434/v1"), ("LM Studio", "http://localhost:1234/v1") })
        {
            var b = new Button { Content = name, FontSize = 12, Padding = new Thickness(8, 2) };
            b.Click += (_, _) => url.Text = u;
            presets.Children.Add(b);
        }
        var urlWarn = new TextBlock { Text = Loc.T("Ai_HttpWarn"), TextWrapping = TextWrapping.Wrap, Foreground = Warn, FontSize = 12, IsVisible = false };

        var model = new ComboBox { IsEditable = true, HorizontalAlignment = HorizontalAlignment.Stretch, Text = s.Model };
        var fetch = new Button { Content = Loc.T("Ai_FetchModels") };
        var modelRow = new DockPanel();
        DockPanel.SetDock(fetch, Dock.Right);
        fetch.Margin = new Thickness(6, 0, 0, 0);
        modelRow.Children.Add(fetch);
        modelRow.Children.Add(model);

        var key = new TextBox { PasswordChar = '•', RevealPassword = false };
        var keyState = new TextBlock { FontSize = 12, Opacity = 0.8, TextWrapping = TextWrapping.Wrap };
        var forget = new Button { Content = Loc.T("Ai_KeyForget"), FontSize = 12, Padding = new Thickness(8, 2) };
        var keyRow = new DockPanel();
        DockPanel.SetDock(forget, Dock.Right);
        forget.Margin = new Thickness(6, 0, 0, 0);
        keyRow.Children.Add(forget);
        keyRow.Children.Add(keyState);

        var maskSecrets = new CheckBox { Content = Loc.T("Ai_MaskSecrets"), IsChecked = s.MaskSecrets };
        var maskUsers = new CheckBox { Content = Loc.T("Ai_MaskUsers"), IsChecked = s.MaskUsers };
        var maskIps = new CheckBox { Content = Loc.T("Ai_MaskIps"), IsChecked = s.MaskIps };
        var maskHosts = new CheckBox { Content = Loc.T("Ai_MaskHosts"), IsChecked = s.MaskHosts };

        var test = new Button { Content = Loc.T("Ai_Test") };
        var testResult = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };

        var details = new StackPanel { Spacing = 6 };
        var urlLabel = Label("Ai_Url");
        details.Children.Add(Label("Ai_Provider"));
        details.Children.Add(provRow);
        details.Children.Add(urlLabel);
        details.Children.Add(url);
        details.Children.Add(presets);
        details.Children.Add(urlWarn);
        details.Children.Add(Label("Ai_Model"));
        details.Children.Add(modelRow);
        details.Children.Add(Label("Ai_Key"));
        details.Children.Add(key);
        details.Children.Add(keyRow);
        details.Children.Add(Label("Ai_Masking"));
        details.Children.Add(maskSecrets);
        details.Children.Add(maskUsers);
        details.Children.Add(maskIps);
        details.Children.Add(maskHosts);
        details.Children.Add(new TextBlock { Text = Loc.T("Ai_MaskNote"), TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.75 });
        var testRow = new StackPanel { Spacing = 6, Margin = new Thickness(0, 8, 0, 0) };
        testRow.Children.Add(test);
        testRow.Children.Add(testResult);
        details.Children.Add(testRow);

        bool claude() => rbClaude.IsChecked == true;
        string? currentKey() => forgetKey ? null : !string.IsNullOrEmpty(key.Text) ? key.Text : Secrets.Unprotect(s.ApiKey);

        // The settings as they are in the dialog now (for test / model list / save)
        AiSettings Now() => new()
        {
            Enabled = enabled.IsChecked == true,
            Provider = claude() ? Ai.Anthropic : Ai.OpenAi,
            BaseUrl = (url.Text ?? "").Trim(),
            Model = (model.Text ?? "").Trim(),
            ApiKey = s.ApiKey,
            MaskSecrets = maskSecrets.IsChecked == true,
            MaskUsers = maskUsers.IsChecked == true,
            MaskIps = maskIps.IsChecked == true,
            MaskHosts = maskHosts.IsChecked == true,
            SendSystem = s.SendSystem,
            AcceptedTerms = s.AcceptedTerms,
            AcceptedAt = s.AcceptedAt
        };

        void Update()
        {
            details.IsEnabled = enabled.IsChecked == true;
            presets.IsVisible = !claude();
            url.PlaceholderText = claude() ? Ai.AnthropicUrl : Ai.OpenAiUrl;
            model.PlaceholderText = claude() ? Ai.AnthropicModel : Loc.T("Ai_ModelHint");
            urlWarn.IsVisible = Ai.InsecureUrl((url.Text ?? "").Trim());
            bool hasKey = !forgetKey && !string.IsNullOrEmpty(s.ApiKey);
            key.PlaceholderText = hasKey ? Loc.T("Ai_KeySavedPh") : claude() ? Loc.T("Ai_KeyPhClaude") : Loc.T("Ai_KeyPhOpenAi");
            keyState.Text = hasKey ? Loc.T("Ai_KeySaved", Secrets.StoreName) : claude() ? Loc.T("Ai_KeyNeeded") : Loc.T("Ai_KeyOptional");
            forget.IsVisible = hasKey;
        }

        enabled.Click += async (_, _) =>
        {
            // Switching on: the responsibility notice must be accepted (once; again when its text changes)
            if (enabled.IsChecked == true && s.AcceptedTerms < Ai.TermsVersion)
            {
                if (await AcceptTerms(owner))
                {
                    s.AcceptedTerms = Ai.TermsVersion;
                    s.AcceptedAt = DateTime.Now;
                }
                else enabled.IsChecked = false;
            }
            Update();
        };
        rbClaude.Click += (_, _) => Update();
        rbOpen.Click += (_, _) => Update();
        url.TextChanged += (_, _) => Update();
        forget.Click += (_, _) => { forgetKey = true; key.Text = ""; Update(); };
        key.TextChanged += (_, _) => { if (!string.IsNullOrEmpty(key.Text)) forgetKey = false; };

        fetch.Click += async (_, _) =>
        {
            fetch.IsEnabled = false;
            testResult.Foreground = null;
            testResult.Text = Loc.T("Ai_Fetching");
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var list = await Ai.ListModelsAsync(Now(), currentKey(), cts.Token);
                var keep = model.Text;
                model.ItemsSource = list;
                model.Text = keep;
                testResult.Text = Loc.T("Ai_ModelsFound", list.Count);
                if (list.Count > 0) model.IsDropDownOpen = true;
            }
            catch (Exception ex) { testResult.Foreground = Bad; testResult.Text = ex is AiException ? ex.Message : Loc.T("Ai_ErrGeneric", ex.Message); }
            finally { fetch.IsEnabled = true; }
        };

        test.Click += async (_, _) =>
        {
            test.IsEnabled = false;
            testResult.Foreground = null;
            testResult.Text = Loc.T("Ai_Testing");
            var sb = new System.Text.StringBuilder();
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                // Nothing from the terminal: a fixed test question
                await Ai.AskAsync(Now(), currentKey(), "Reply with one short sentence.",
                    new[] { new AiMessage("user", Loc.T("Ai_TestQuestion")) }, p => { lock (sb) sb.Append(p); }, cts.Token);
                string answer;
                lock (sb) answer = sb.ToString().Trim();
                testResult.Foreground = Good;
                testResult.Text = Loc.T("Ai_TestOk", answer.Length > 200 ? answer[..200] + "…" : answer);
            }
            catch (Exception ex) { testResult.Foreground = Bad; testResult.Text = ex is AiException ? ex.Message : Loc.T("Ai_ErrGeneric", ex.Message); }
            finally { test.IsEnabled = true; }
        };

        var save = new Button { Content = Loc.T("Km_Save"), IsDefault = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        var cancel = new Button { Content = Loc.T("Btn_Cancel"), IsCancel = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);

        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(enabled);
        body.Children.Add(about);
        body.Children.Add(details);

        var root = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = body, MaxHeight = 680 });

        var w = new Window
        {
            Title = Loc.T("Ai_SettingsTitle"),
            Width = 560,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = root
        };
        cancel.Click += (_, _) => w.Close();
        save.Click += (_, _) =>
        {
            var n = Now();
            if (forgetKey) { Secrets.Forget(s.ApiKey); n.ApiKey = null; }
            if (!string.IsNullOrEmpty(key.Text))
            {
                var blob = Secrets.Protect(key.Text);
                if (blob == null)
                {
                    _ = Dialogs.Message(Loc.T("Ai_Title"), Loc.T("Ai_KeyNoStore"), w);
                    return; // never kept in plain text
                }
                if (!forgetKey && s.ApiKey != null && s.ApiKey != blob) Secrets.Forget(s.ApiKey);
                n.ApiKey = blob;
            }
            AppData.Settings.Ai = n;
            AppData.SaveSettings();
            w.Close();
        };

        Update();
        await w.ShowDialog(owner);
    }

    /// <summary>The responsibility notice with an "I accept" checkbox. True = accepted.</summary>
    public static async Task<bool> AcceptTerms(Window owner)
    {
        var text = new SelectableTextBlock { Text = Loc.T("Ai_Terms"), TextWrapping = TextWrapping.Wrap };
        var accept = new CheckBox { Content = new TextBlock { Text = Loc.T("Ai_TermsAccept"), TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold }, Margin = new Thickness(0, 12, 0, 0) };
        var ok = new Button { Content = Loc.T("Ai_TermsOk"), IsEnabled = false, MinWidth = 110, HorizontalContentAlignment = HorizontalAlignment.Center };
        var cancel = new Button { Content = Loc.T("Btn_Cancel"), IsCancel = true, IsDefault = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        accept.Click += (_, _) => ok.IsEnabled = accept.IsChecked == true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = Loc.T("Ai_TermsTitle"), FontWeight = FontWeight.SemiBold, FontSize = 16, Foreground = Warn, Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap });
        body.Children.Add(text);
        body.Children.Add(accept);
        var root = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = body, MaxHeight = 560 });
        var w = new Window
        {
            Title = Loc.T("Ai_Title"),
            Width = 600,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = root
        };
        bool accepted = false;
        ok.Click += (_, _) => { accepted = accept.IsChecked == true; w.Close(); };
        cancel.Click += (_, _) => w.Close();
        await w.ShowDialog(owner);
        return accepted;
    }

    static TextBlock Label(string key) =>
        new() { Text = Loc.T(key), FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) };
}
