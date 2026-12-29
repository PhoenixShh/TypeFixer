using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using TypeFlow.App.Controls;
using TypeFlow.App.Localization;
using TypeFlow.App.Services;
using TypeFlow.Core;

namespace TypeFlow.App;

public partial class MainWindow : ChromeWindow
{
    private bool _trayHintShown;

    public MainWindow()
    {
        InitializeComponent();
        EnableWindowMemory(WindowMemory.MainKey, rememberPosition: true);
        EnableContentAutoFit();
        Closing += MainWindow_Closing;
        AppState.SettingsChanged += RefreshAll;
        AppState.StatusChanged += OnStatusChanged;
        AppState.SnippetsChanged += RefreshAll;
        AppState.EnabledChanged += OnEnabledChanged;
        Loc.LanguageChanged += OnLanguageChanged;
        RefreshAll();
        UpdateStatusLine(Loc.Get("Ready"));
    }

    private App AppInstance => (App)Application.Current;

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (AppInstance.ReallyExit) return;
        e.Cancel = true;
        Hide();
        if (!_trayHintShown && Application.Current is App app)
        {
            _trayHintShown = true;
            app.ShowTrayBalloon(Loc.Get("TrayBalloonTitle"), Loc.Get("TrayBalloonText"));
        }
    }

    private void OnLanguageChanged() => Dispatcher.BeginInvoke(() =>
    {
        WorkHint.Text = Loc.Get("WorkHintDefault");
        UpdateStatusLine(Loc.Get("Ready"));
        RefreshAll();
    });

    private void OnStatusChanged(string message)
    {
        // Capture the kind together with the message; the property may already hold a newer value
        // by the time the dispatcher runs this callback.
        StatusKind kind = AppState.LastStatusKind;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (string.IsNullOrWhiteSpace(message)) UpdateStatusLine(Loc.Get("Ready"), StatusKind.Neutral);
            else UpdateStatusLine(message, kind);
        }));
    }

    private void UpdateStatusLine(string message, StatusKind kind = StatusKind.Neutral)
    {
        StatusText.SetStatus(message, kind);
    }

    private void OnEnabledChanged() => Dispatcher.BeginInvoke(RefreshAll);

    public void RefreshAll()
    {
        try
        {
            AppSettings s = AppState.Settings;
            HkConvert.Text = FormatHotkey(s, "convert");
            HkReverse.Text = FormatHotkey(s, "reverse");
            HkCase.Text = FormatHotkey(s, "case");
            HkSearch.Text = FormatHotkey(s, "webSearch");
            HkTranslate.Text = FormatHotkey(s, "webTranslate");
            HkQr.Text = FormatHotkey(s, "qr");
            HkSave.Text = FormatHotkey(s, "saveSnippet");
            HkLoad.Text = FormatHotkey(s, "loadSnippet");
            HkOcr.Text = FormatHotkey(s, "ocr");

            int activeHotkeys = s.Hotkeys.Values.Count(h => h.Enabled && h.Combined != 0);
            KpiHotkeys.Text = Loc.Format("KpiHotkeysFormat", Loc.Number(activeHotkeys));
            KpiOps.Text = Loc.Format("KpiOpsFormat", Loc.Number(9));
            KpiLang.Text = LanguageCatalog.SecondaryDisplayName(s.SecondaryLang, Loc.Current);
            TranslateHint.Text = Loc.Format("TranslateHintFormat", UiText.TranslateLanguageName(s.TranslateToLang));

            BtnDisable.Content = Loc.Get(AppState.IsEnabled ? "BtnDisable" : "BtnEnable");
            var triggers = new List<string>();
            if (s.IsMouseEnable && s.MiddleMouseOperation != Operation.None)
                triggers.Add(Loc.Format("TriggerMouseFormat", UiText.OperationTitle(s.MiddleMouseOperation)));
            if (s.IsClapsEnable && s.ClapsOperation != Operation.None)
                triggers.Add(Loc.Format("TriggerClapFormat", UiText.OperationTitle(s.ClapsOperation)));
            TriggerHint.Text = triggers.Count > 0
                ? Loc.Format("TriggerActivePrefix", string.Join(" · ", triggers))
                : Loc.Get("TriggerNone");
            UpdateCounters();
        }
        catch { }
    }

    private static string FormatHotkey(AppSettings settings, string key) => UiText.HotkeyDisplay(settings.Hotkey(key));

    private void WorkBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => UpdateCounters();

    private void UpdateCounters()
    {
        try
        {
            string text = WorkBox.Text ?? string.Empty;
            CountersText.Text = Loc.Format("CountersFormat",
                Loc.Number(TextStats.CountWords(text)), Loc.Number(TextStats.CountChars(text)));
        }
        catch { }
    }

    private LayoutConverter ManualConverter() => AppState.Converter;

    private void BtnConvert_Click(object sender, RoutedEventArgs e)
    {
        string text = WorkBox.Text ?? string.Empty;
        if (text.Length == 0) return;
        WorkBox.Text = ManualConverter().ConvertVirtual(text, activeWindowLangEnglish: WebLinks.IsMostlyEnglish(text));
        WorkHint.Text = Loc.Get("WorkHintConverted");
    }

    private void BtnReverse_Click(object sender, RoutedEventArgs e)
    {
        WorkBox.Text = LayoutConverter.ConvertReverse(WorkBox.Text, AppState.Settings.IgnoreEnglishWhenReverse);
        WorkHint.Text = Loc.Get("WorkHintReversed");
    }

    private void BtnCase_Click(object sender, RoutedEventArgs e)
    {
        WorkBox.Text = LayoutConverter.ConvertUpperLower(WorkBox.Text);
        WorkHint.Text = Loc.Get("WorkHintCase");
    }

    private void BtnQr_Click(object sender, RoutedEventArgs e)
    {
        string text = WorkBox.Text ?? string.Empty;
        if (text.Length == 0) return;
        new QrWindow(text).Show();
    }

    private void BtnCopy_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(WorkBox.Text) && ClipboardService.SetClipboardText(WorkBox.Text))
            WorkHint.Text = Loc.Get("WorkHintCopied");
    }

    private void BtnPaste_Click(object sender, RoutedEventArgs e)
    {
        string? text = ClipboardService.GetClipboardText();
        if (text is not null) WorkBox.Text = text;
    }

    private void BtnClear_Click(object sender, RoutedEventArgs e)
    {
        WorkBox.Clear();
        WorkHint.Text = Loc.Get("WorkHintDefault");
    }

    private void BtnSearch_Click(object sender, RoutedEventArgs e) => RunSearch();

    private void SearchBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter) RunSearch();
    }

    private void RunSearch()
    {
        string query = string.IsNullOrWhiteSpace(SearchBox.Text) ? (WorkBox.Text ?? string.Empty) : SearchBox.Text;
        if (string.IsNullOrWhiteSpace(query)) return;
        OperationRunner.OpenSafeUrl(WebLinks.SearchUrl(query.Trim()));
        AppState.SetStatus(Loc.Get("StatusWebSearchOpened"), StatusKind.Info);
    }

    private void BtnTranslate_Click(object sender, RoutedEventArgs e) => RunTranslate();

    private void TranslateBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter) RunTranslate();
    }

    private void RunTranslate()
    {
        string text = string.IsNullOrWhiteSpace(TranslateBox.Text) ? (WorkBox.Text ?? string.Empty) : TranslateBox.Text;
        if (string.IsNullOrWhiteSpace(text)) return;
        OperationRunner.OpenSafeUrl(WebLinks.TranslateUrl(text.Trim(), AppState.Settings.TranslateToLang, AppState.Settings.TranslateBiDirectional));
        AppState.SetStatus(Loc.Get("StatusWebTranslateOpened"), StatusKind.Info);
    }

    private void BtnSnippets_Click(object sender, RoutedEventArgs e) => AppInstance.ShowSnippets();

    private void BtnSettings_Click(object sender, RoutedEventArgs e) => AppInstance.ShowSettings();

    private void BtnHelp_Click(object sender, RoutedEventArgs e) => AppInstance.ShowInfo(Loc.Get("InfoHelpTitle"), Loc.Get("HelpText"));

    private void BtnAbout_Click(object sender, RoutedEventArgs e) => AppInstance.ShowInfo(Loc.Get("InfoAboutTitle"), UiText.AboutText());

    private void BtnDisable_Click(object sender, RoutedEventArgs e)
    {
        AppState.SetEnabled(!AppState.IsEnabled);
        RefreshAll();
    }

    private void BtnBatch_Click(object sender, RoutedEventArgs e) => AppInstance.ShowBatch();
    private void BtnOcr_Click(object sender, RoutedEventArgs e) => AppInstance.ShowOcr();
    private void BtnBackup_Click(object sender, RoutedEventArgs e) => AppInstance.ShowBackup();
    private void BtnUpdate_Click(object sender, RoutedEventArgs e) => AppInstance.ShowUpdate();
    private void BtnCloud_Click(object sender, RoutedEventArgs e) => AppInstance.ShowCloud();
    private void BtnAi_Click(object sender, RoutedEventArgs e) => AppInstance.ShowAi();

    private void BtnAiTranslate_Click(object sender, RoutedEventArgs e)
    {
        string text = string.IsNullOrWhiteSpace(TranslateBox.Text) ? (WorkBox.Text ?? string.Empty) : TranslateBox.Text;
        if (string.IsNullOrWhiteSpace(text)) return;
        AppInstance.ShowAi(text.Trim(), AiTasks.Translate);
    }

    public void SetWorkspaceText(string text)
    {
        WorkBox.Text = text ?? string.Empty;
        WorkBox.Focus();
        WorkBox.CaretIndex = WorkBox.Text.Length;
        WorkHint.Text = Loc.Get("OcrSentToWorkspace");
    }
}
