using System.Windows;
using System.Windows.Controls;
using TypeFlow.App.Controls;
using TypeFlow.App.Localization;
using TypeFlow.App.Services;
using TypeFlow.Core;

namespace TypeFlow.App;

public partial class AiWindow : ChromeWindow
{
    private sealed class ChoiceItem
    {
        public string Code { get; init; } = "";
        public string Name { get; init; } = "";
        public override string ToString() => Name;
    }

    private bool _loading = true;
    private bool _busy;
    private bool _targetTouched;
    private bool _settingTarget;
    private int _runId;
    private CancellationTokenSource? _cts;

    public AiWindow(string? initialText = null, string? initialAction = null)
    {
        InitializeComponent();
        EnableWindowMemory(WindowMemory.AiKey);
        EnableContentAutoFit();
        ActionCombo.ItemContainerStyle = (Style)FindResource("DarkComboItem");
        ToneCombo.ItemContainerStyle = (Style)FindResource("DarkComboItem");
        TargetLangCombo.ItemContainerStyle = (Style)FindResource("DarkComboItem");
        Populate();
        if (!string.IsNullOrEmpty(initialText)) InputBox.Text = initialText;
        if (!string.IsNullOrEmpty(initialAction))
        {
            ActionCombo.SelectedItem = ActionCombo.Items.OfType<ChoiceItem>().FirstOrDefault(i => i.Code == initialAction)
                                      ?? ActionCombo.Items.OfType<ChoiceItem>().FirstOrDefault();
        }
        _loading = false;
        ApplyAutoTarget();
        UpdateOptionVisibility();
        UpdateProviderState();
        CloudService.StateChanged += OnCloudStateChanged;
        Loc.LanguageChanged += OnLanguageChanged;
        AppState.SettingsChanged += OnSettingsChanged;
        Closed += (_, _) =>
        {
            CloudService.StateChanged -= OnCloudStateChanged;
            Loc.LanguageChanged -= OnLanguageChanged;
            AppState.SettingsChanged -= OnSettingsChanged;
            try { _cts?.Cancel(); _cts?.Dispose(); } catch { }
        };
    }

    public void LoadDemo()
    {
        InputBox.Text = "سلام دنیا! این یک متن نمونه برای ترجمه با هوش مصنوعی است.";
        ActionCombo.SelectedItem = ActionCombo.Items.OfType<ChoiceItem>().FirstOrDefault(i => i.Code == AiTasks.Translate);
        ResultBox.Text = "Hello world! This is a sample text for AI translation.";
        AiStatus.SetStatus(Loc.Format("AiDoneFormat", Loc.Get("CloudAiProviderCloud"), "gemini-3.5-flash-lite"), StatusKind.Success);
        UpdateProviderState();
    }

    private void Populate()
    {
        string action = (ActionCombo.SelectedItem as ChoiceItem)?.Code ?? AiTasks.Translate;
        string tone = (ToneCombo.SelectedItem as ChoiceItem)?.Code ?? AiTones.Clear;
        string lang = _targetTouched
            ? (TargetLangCombo.SelectedItem as ChoiceItem)?.Code ?? AppState.Settings.TranslateToLang
            : AutoTargetFor(InputBox.Text ?? string.Empty);
        ActionCombo.ItemsSource = new List<ChoiceItem>
        {
            new() { Code = AiTasks.Translate, Name = Loc.Get("AiActionTranslate") },
            new() { Code = AiTasks.CleanOcr, Name = Loc.Get("AiActionCleanOcr") },
            new() { Code = AiTasks.Rewrite, Name = Loc.Get("AiActionRewrite") },
            new() { Code = AiTasks.Summarize, Name = Loc.Get("AiActionSummarize") }
        };
        ToneCombo.ItemsSource = new List<ChoiceItem>
        {
            new() { Code = AiTones.Clear, Name = Loc.Get("AiToneClear") },
            new() { Code = AiTones.Formal, Name = Loc.Get("AiToneFormal") },
            new() { Code = AiTones.Concise, Name = Loc.Get("AiToneConcise") }
        };
        var langs = LanguageCatalog.TranslationTargets
            .Select(t => new ChoiceItem { Code = t.Code, Name = UiText.TranslateLanguageName(t.Code) }).ToList();
        if (langs.All(t => !t.Code.Equals(AppState.Settings.TranslateToLang, StringComparison.OrdinalIgnoreCase)))
            langs.Add(new ChoiceItem { Code = AppState.Settings.TranslateToLang, Name = UiText.TranslateLanguageName(AppState.Settings.TranslateToLang) });
        TargetLangCombo.ItemsSource = langs;
        ActionCombo.SelectedItem = ActionCombo.Items.OfType<ChoiceItem>().FirstOrDefault(i => i.Code == action) ?? ActionCombo.Items.OfType<ChoiceItem>().FirstOrDefault();
        ToneCombo.SelectedItem = ToneCombo.Items.OfType<ChoiceItem>().FirstOrDefault(i => i.Code == tone) ?? ToneCombo.Items.OfType<ChoiceItem>().FirstOrDefault();
        _settingTarget = true;
        TargetLangCombo.SelectedItem = TargetLangCombo.Items.OfType<ChoiceItem>().FirstOrDefault(i => i.Code.Equals(lang, StringComparison.OrdinalIgnoreCase))
                                       ?? TargetLangCombo.Items.OfType<ChoiceItem>().FirstOrDefault(i => i.Code.Equals(AppState.Settings.TranslateToLang, StringComparison.OrdinalIgnoreCase))
                                       ?? TargetLangCombo.Items.OfType<ChoiceItem>().FirstOrDefault();
        _settingTarget = false;
    }

    /// <summary>
    /// Direction-aware default target: Persian (or other non-Latin) text translates to English when
    /// bi-directional translation is enabled; English text translates to the configured target.
    /// </summary>
    private static string AutoTargetFor(string? text) =>
        WebLinks.TranslateTargetFor(text, AppState.Settings.TranslateToLang, AppState.Settings.TranslateBiDirectional);

    private void ApplyAutoTarget()
    {
        if (_targetTouched) return;
        string code = AutoTargetFor(InputBox.Text ?? string.Empty);
        ChoiceItem? item = TargetLangCombo.Items.OfType<ChoiceItem>()
            .FirstOrDefault(i => i.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
        if (item is null) return;
        _settingTarget = true;
        TargetLangCombo.SelectedItem = item;
        _settingTarget = false;
    }

    private void InputBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        ApplyAutoTarget();
    }

    private void TargetLangCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _settingTarget) return;
        _targetTouched = true;
    }

    private void UpdateOptionVisibility()
    {
        string action = (ActionCombo.SelectedItem as ChoiceItem)?.Code ?? AiTasks.Translate;
        TonePanel.Visibility = action == AiTasks.Rewrite ? Visibility.Visible : Visibility.Collapsed;
        TargetLangCombo.IsEnabled = action == AiTasks.Translate && !_busy;
    }

    private void UpdateProviderState()
    {
        AiError? reason = CloudService.AiNotReadyReason();
        string text;
        if (reason == AiError.ConsentRequired) text = Loc.Get("AiNotReadyConsent");
        else if (reason == AiError.MissingKey) text = Loc.Get("AiNotReadyKey");
        else if (reason == AiError.NotConfigured) text = Loc.Get("AiNotReadyNotConfigured");
        else if (reason is AiError.AuthRequired or AiError.NotSignedIn) text = Loc.Get("AiNotReadySignIn");
        else if (reason == AiError.CloudUnavailable) text = Loc.Get("AiNotReadyCloudUnavailable");
        else if (AiProviders.IsCloud(AppState.Settings.AiProvider)) text = Loc.Get("AiReadyCloud");
        else if (AiProviders.Resolve(AppState.Settings.AiProvider).Protocol == AiProtocol.FirebaseAi)
            text = Loc.Format("AiReadyFirebaseFormat", AppState.Settings.AiByokModel);
        else text = Loc.Format("AiReadyByokFormat", AppState.Settings.AiByokModel);
        ProviderStateText.Text = text;
        // Consent can still be granted from the run click (the consent dialog), so only a missing
        // key or an unreachable source disables the button.
        if (!_busy) BtnRun.IsEnabled = reason is null or AiError.ConsentRequired;
    }

    private void OnCloudStateChanged() => Dispatcher.BeginInvoke(new Action(UpdateProviderState));

    private void OnSettingsChanged() => Dispatcher.BeginInvoke(new Action(UpdateProviderState));

    private void OnLanguageChanged() => Dispatcher.BeginInvoke(new Action(() =>
    {
        if (!IsLoaded) return;
        bool previous = _loading;
        _loading = true;
        Populate();
        _loading = previous;
        UpdateOptionVisibility();
        UpdateProviderState();
    }));

    private void ActionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        UpdateOptionVisibility();
        if ((ActionCombo.SelectedItem as ChoiceItem)?.Code == AiTasks.Translate) ApplyAutoTarget();
    }

    private void ToneCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Tone is read at run time; nothing else to update.
    }

    private async void BtnRun_Click(object sender, RoutedEventArgs e)
    {
        string text = InputBox.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            AiStatus.SetStatus(Loc.Get("AiErrorEmptyInput"), StatusKind.Error);
            return;
        }
        if (!CloudService.EnsureAiConsent(this))
        {
            AiStatus.SetStatus(Loc.Get("AiErrorConsentRequired"), StatusKind.Error);
            UpdateProviderState();
            return;
        }
        string action = (ActionCombo.SelectedItem as ChoiceItem)?.Code ?? AiTasks.Translate;
        string tone = (ToneCombo.SelectedItem as ChoiceItem)?.Code ?? AiTones.Clear;
        string language = (TargetLangCombo.SelectedItem as ChoiceItem)?.Code ?? AppState.Settings.TranslateToLang;
        var request = new AiRequest(
            action,
            text,
            action == AiTasks.Translate ? language : null,
            action == AiTasks.Rewrite ? tone : null);
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        int runId = ++_runId;
        SetBusy(true);
        AiStatus.SetStatus(Loc.Get("AiWorking"), StatusKind.Neutral);
        try
        {
            AiResponse response = await CloudService.RunAiAsync(request, _cts.Token, (part, total) =>
            {
                if (total <= 1) return;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (runId == _runId)
                        AiStatus.SetStatus(Loc.Format("AiChunkProgressFormat", Loc.Number(part), Loc.Number(total)), StatusKind.Neutral);
                }));
            });
            if (runId != _runId) return;
            CloudService.AdoptSwitchedAiModel(response);
            ResultBox.Text = response.Text;
            string providerName = AiProviderText.Name(response.Provider);
            AiStatus.SetStatus(Loc.Format("AiDoneFormat", providerName, response.Model), StatusKind.Success);
        }
        catch (AiException ex)
        {
            if (runId == _runId) AiStatus.SetStatus(CloudService.DescribeAiError(ex), StatusKind.Error);
        }
        catch (OperationCanceledException)
        {
            if (runId == _runId) AiStatus.SetStatus(Loc.Get("OcrErrorCancelled"), StatusKind.Warning);
        }
        catch (Exception ex)
        {
            if (runId == _runId) AiStatus.SetStatus(Loc.Format("CloudCallFailedFormat", ex.Message), StatusKind.Error);
        }
        finally
        {
            if (runId == _runId) SetBusy(false);
        }
    }

    private void BtnStop_Click(object sender, RoutedEventArgs e)
    {
        _runId++;
        try { _cts?.Cancel(); } catch { }
        SetBusy(false);
        AiStatus.SetStatus(Loc.Get("OcrErrorCancelled"), StatusKind.Warning);
    }

    private void BtnCloud_Click(object sender, RoutedEventArgs e)
    {
        var window = new CloudWindow { Owner = this };
        window.ShowDialog();
        UpdateProviderState();
    }

    private void BtnCopy_Click(object sender, RoutedEventArgs e)
    {
        string text = ResultBox.Text ?? string.Empty;
        if (text.Length == 0) return;
        bool copied = ClipboardService.SetClipboardText(text);
        AiStatus.SetStatus(copied ? Loc.Get("AiCopied") : Loc.Get("ClipClipboardUnavailable"), copied ? StatusKind.Success : StatusKind.Error);
    }

    private void BtnToWorkspace_Click(object sender, RoutedEventArgs e)
    {
        string text = ResultBox.Text ?? string.Empty;
        if (text.Length == 0) return;
        if (Application.Current is App app)
        {
            app.SendTextToWorkspace(text);
            AiStatus.SetStatus(Loc.Get("AiSentToWorkspace"), StatusKind.Success);
        }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private void SetBusy(bool busy)
    {
        _busy = busy;
        InputBox.IsEnabled = !busy;
        ActionCombo.IsEnabled = !busy;
        ToneCombo.IsEnabled = !busy;
        TargetLangCombo.IsEnabled = !busy && (ActionCombo.SelectedItem as ChoiceItem)?.Code == AiTasks.Translate;
        BtnRun.IsEnabled = !busy;
        BtnStop.IsEnabled = busy;
        BtnCloud.IsEnabled = !busy;
        BtnCopy.IsEnabled = !busy;
        BtnToWorkspace.IsEnabled = !busy;
        AiProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        UpdateProviderState();
    }
}
