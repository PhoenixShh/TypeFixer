using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TypeFlow.App.Controls;
using TypeFlow.App.Localization;
using TypeFlow.App.Services;
using TypeFlow.Core;
using Brush = System.Windows.Media.Brush;

namespace TypeFlow.App;

public partial class SettingsWindow : ChromeWindow
{
    private sealed class LangItem
    {
        public int Lcid { get; init; }
        public string Name { get; init; } = "";
        public override string ToString() => Name;
    }

    private sealed class OpItem
    {
        public Operation Op { get; init; }
        public string Name { get; init; } = "";
        public override string ToString() => Name;
    }

    private sealed class TextItem
    {
        public string Code { get; init; } = "";
        public string Name { get; init; } = "";
        public override string ToString() => Name;
    }

    private List<OpItem> _triggerOperations = new();
    private bool _loading = true;
    private bool _hotkeysDirty;
    private readonly Dictionary<string, HotkeySetting> _originalHotkeys = new();

    public SettingsWindow()
    {
        InitializeComponent();
        EnableWindowMemory(WindowMemory.SettingsKey);
        EnableContentAutoFit();
        Closing += SettingsWindow_Closing;
        foreach (KeyValuePair<string, HotkeySetting> pair in AppState.Settings.Hotkeys)
            _originalHotkeys[pair.Key] = new HotkeySetting { Combined = pair.Value.Combined, Enabled = pair.Value.Enabled };
        foreach (ComboBox combo in new[] { LangCombo, TranslateLangCombo, UiLangCombo, ThemeCombo, MouseOpCombo, ClapOpCombo, SoundCombo, OcrLangCombo })
            combo.ItemContainerStyle = (Style)FindResource("DarkComboItem");

        BuildTriggerOperations();
        PopulateCombos();
        LoadValues();
        BuildHotkeyRows();
        ClapSensSlider.ValueChanged += (_, _) => SensValue.Text = Loc.Number((int)Math.Round(ClapSensSlider.Value));
        ClapGapSlider.ValueChanged += (_, _) => GapValue.Text = Loc.Number((int)Math.Round(ClapGapSlider.Value));
        FontScaleSlider.ValueChanged += (_, _) => UpdateFontScaleLabel();
        Loc.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) => Loc.LanguageChanged -= OnLanguageChanged;
        _loading = false;
    }

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || Tabs is null) return;
        RequestAutoFit();
    }

    private static Brush Brush(string key) => ThemeService.Brush(key);

    private void BuildTriggerOperations()
    {
        _triggerOperations = new List<OpItem>
        {
            new() { Op = Operation.None, Name = Loc.Get("OperationNone") },
            new() { Op = Operation.ConvertLayout, Name = UiText.OperationTitle(Operation.ConvertLayout) },
            new() { Op = Operation.Reverse, Name = UiText.OperationTitle(Operation.Reverse) },
            new() { Op = Operation.UpperLower, Name = UiText.OperationTitle(Operation.UpperLower) },
            new() { Op = Operation.WebSearch, Name = UiText.OperationTitle(Operation.WebSearch) },
            new() { Op = Operation.WebTranslate, Name = UiText.OperationTitle(Operation.WebTranslate) },
            new() { Op = Operation.QrCode, Name = UiText.OperationTitle(Operation.QrCode) },
            new() { Op = Operation.SaveSnippet, Name = UiText.OperationTitle(Operation.SaveSnippet) },
            new() { Op = Operation.LoadSnippet, Name = UiText.OperationTitle(Operation.LoadSnippet) }
        };
    }

    private void PopulateCombos()
    {
        var languages = new List<LangItem>();
        foreach (LanguageOption option in LanguageCatalog.SecondaryCore)
            languages.Add(new LangItem { Lcid = option.Lcid, Name = option.DisplayName(Loc.Current) });
        try
        {
            foreach (System.Windows.Forms.InputLanguage input in System.Windows.Forms.InputLanguage.InstalledInputLanguages)
            {
                int lcid = input.Culture.LCID;
                if (languages.Any(l => l.Lcid == lcid)) continue;
                if (!LanguageCatalog.IsSupportedSecondary(lcid)) continue;
                languages.Add(new LangItem { Lcid = lcid, Name = LanguageCatalog.SecondaryDisplayName(lcid, Loc.Current) });
            }
        }
        catch { }
        int saved = AppState.Settings.SecondaryLang;
        if (LanguageCatalog.IsSupportedSecondary(saved) && languages.All(l => l.Lcid != saved))
            languages.Add(new LangItem { Lcid = saved, Name = LanguageCatalog.SecondaryDisplayName(saved, Loc.Current) });
        LangCombo.ItemsSource = languages;

        var translate = LanguageCatalog.TranslationTargets
            .Select(t => new TextItem { Code = t.Code, Name = UiText.TranslateLanguageName(t.Code) }).ToList();
        if (translate.All(t => !t.Code.Equals(AppState.Settings.TranslateToLang, StringComparison.OrdinalIgnoreCase)))
            translate.Add(new TextItem { Code = AppState.Settings.TranslateToLang, Name = UiText.TranslateLanguageName(AppState.Settings.TranslateToLang) });
        TranslateLangCombo.ItemsSource = translate;

        UiLangCombo.ItemsSource = new List<TextItem>
        {
            new() { Code = "fa", Name = Loc.Get("UiLanguageFa") },
            new() { Code = "en", Name = Loc.Get("UiLanguageEn") }
        };

        ThemeCombo.ItemsSource = new List<TextItem>
        {
            new() { Code = AppSettings.ThemeAmberNight, Name = Loc.Get("ThemeNameAmber") },
            new() { Code = AppSettings.ThemePaperInk, Name = Loc.Get("ThemeNamePaper") }
        };

        OcrLangCombo.ItemsSource = OcrLanguages.Codes
            .Select(code => new TextItem { Code = code, Name = UiText.TranslateLanguageName(code) }).ToList();

        MouseOpCombo.ItemsSource = _triggerOperations;
        ClapOpCombo.ItemsSource = _triggerOperations;

        SoundCombo.ItemsSource = new[]
        {
            new TextItem { Code = "sound1", Name = Loc.Format("SoundOptionFormat", Loc.Number(1)) },
            new TextItem { Code = "sound2", Name = Loc.Format("SoundOptionFormat", Loc.Number(2)) },
            new TextItem { Code = "sound3", Name = Loc.Format("SoundOptionFormat", Loc.Number(3)) }
        };
    }

    private void LoadValues()
    {
        AppSettings s = AppState.Settings;
        bool previousLoading = _loading;
        _loading = true;
        LangCombo.SelectedItem = LangCombo.Items.OfType<LangItem>().FirstOrDefault(l => l.Lcid == s.SecondaryLang) ?? LangCombo.Items.OfType<LangItem>().FirstOrDefault();
        TranslateLangCombo.SelectedItem = TranslateLangCombo.Items.OfType<TextItem>().FirstOrDefault(t => t.Code.Equals(s.TranslateToLang, StringComparison.OrdinalIgnoreCase)) ?? TranslateLangCombo.Items.OfType<TextItem>().FirstOrDefault();
        UiLangCombo.SelectedItem = UiLangCombo.Items.OfType<TextItem>().FirstOrDefault(t => t.Code == s.UiLanguage) ?? UiLangCombo.Items.OfType<TextItem>().FirstOrDefault();
        ThemeCombo.SelectedItem = ThemeCombo.Items.OfType<TextItem>().FirstOrDefault(t => t.Code == s.Theme) ?? ThemeCombo.Items.OfType<TextItem>().FirstOrDefault();
        ChkAutoUpdate.IsChecked = s.AutoCheckUpdates;
        OcrLangCombo.SelectedItem = OcrLangCombo.Items.OfType<TextItem>().FirstOrDefault(t => t.Code == s.OcrLanguage) ?? OcrLangCombo.Items.OfType<TextItem>().FirstOrDefault();
        ChkWindowsOcr.IsChecked = s.UseWindowsOcr;
        ChkIgnoreUpper.IsChecked = s.IgnoreUpperCase;
        ChkIgnoreEngReverse.IsChecked = s.IgnoreEnglishWhenReverse;
        ChkBiDirectional.IsChecked = s.TranslateBiDirectional;

        ChkMouse.IsChecked = s.IsMouseEnable;
        MouseOpCombo.SelectedItem = _triggerOperations.FirstOrDefault(o => o.Op == s.MiddleMouseOperation) ?? _triggerOperations[0];
        ChkClap.IsChecked = s.IsClapsEnable;
        ClapOpCombo.SelectedItem = _triggerOperations.FirstOrDefault(o => o.Op == s.ClapsOperation) ?? _triggerOperations[0];
        ClapSensSlider.Value = s.ClapSensitivity;
        ClapGapSlider.Value = s.ClapMaxGapMs;
        SensValue.Text = Loc.Number(s.ClapSensitivity);
        GapValue.Text = Loc.Number(s.ClapMaxGapMs);

        ChkStartup.IsChecked = StartupService.IsEnabled();
        ChkDesktopNotifications.IsChecked = s.ShowDesktopNotifications;
        ChkSplash.IsChecked = s.ShowSplash;
        ChkIndicators.IsChecked = s.ShowIndicatorsBar;
        ChkMarker.IsChecked = s.ShowLanguageMarker;
        ChkVirtualApi.IsChecked = s.UseWindowsVirtualChars;
        ChkReverseModB.IsChecked = s.ReverseSpecialMode;
        ChkSound.IsChecked = s.SoundEnable;
        SoundCombo.SelectedItem = SoundCombo.Items.OfType<TextItem>().FirstOrDefault(t => t.Code == s.SoundName) ?? SoundCombo.Items.OfType<TextItem>().LastOrDefault();
        FontScaleSlider.Value = Math.Round(s.FontScale * 100);
        UpdateFontScaleLabel();
        _loading = previousLoading;
    }

    private void UpdateFontScaleLabel()
    {
        if (FontScaleValue is null) return;
        FontScaleValue.Text = Loc.Format("FontSizeValueFormat", Loc.Number((int)Math.Round(FontScaleSlider.Value)));
    }

    private void BuildHotkeyRows()
    {
        HotkeyPanel.Children.Clear();
        foreach (var def in UiText.HotkeyDefinitions)
        {
            HotkeySetting setting = AppState.Settings.Hotkey(def.Key);
            string title = Loc.Get(def.TitleKey);
            string desc = Loc.Get(def.DescKey);
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var texts = new StackPanel();
            var titleBlock = new TextBlock { Text = title, Foreground = Brush("InkBrush"), FontWeight = FontWeights.SemiBold };
            titleBlock.SetResourceReference(TextBlock.FontSizeProperty, FontScale.Key(12.5));
            var descBlock = new TextBlock { Text = desc, Foreground = Brush("MutedBrush") };
            descBlock.SetResourceReference(TextBlock.FontSizeProperty, FontScale.Key(10.5));
            texts.Children.Add(titleBlock);
            texts.Children.Add(descBlock);
            Grid.SetColumn(texts, 0);
            grid.Children.Add(texts);

            var chipBorder = new Border { Style = (Style)FindResource("HotkeyChipStyle"), Margin = new Thickness(10, 0, 10, 0) };
            var chipText = new TextBlock
            {
                Text = UiText.HotkeyDisplay(setting),
                FontFamily = (FontFamily)FindResource("MonoFont"),
                FontWeight = FontWeights.Bold,
                Foreground = Brush(setting.Enabled && setting.Combined != 0 ? "AccentBrush" : "DimBrush")
            };
            chipText.SetResourceReference(TextBlock.FontSizeProperty, FontScale.Key(11.5));
            chipBorder.Child = chipText;
            Grid.SetColumn(chipBorder, 1);
            grid.Children.Add(chipBorder);

            var button = new Button
            {
                Content = Loc.Get("BtnChangeKey"),
                Style = (Style)FindResource("GhostButton"),
                Padding = new Thickness(10, 4, 10, 4)
            };
            button.Click += (_, _) =>
            {
                var dialog = new HotkeyDialog(title, desc, setting) { Owner = this };
                if (dialog.ShowDialog() == true)
                {
                    setting.Combined = dialog.ResultCombined;
                    setting.Enabled = dialog.ResultEnabled;
                    _hotkeysDirty = true;
                    AppState.SaveSettings();
                    BuildHotkeyRows();
                }
            };
            Grid.SetColumn(button, 2);
            grid.Children.Add(button);

            HotkeyPanel.Children.Add(grid);
        }
    }

    private void OnLanguageChanged() => Dispatcher.BeginInvoke(() =>
    {
        if (!IsLoaded) return;
        bool wasLoading = _loading;
        _loading = true;
        BuildTriggerOperations();
        PopulateCombos();
        LoadValues();
        BuildHotkeyRows();
        _loading = wasLoading;
    });

    private void LangCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (LangCombo.SelectedItem is LangItem lang)
            ChkIgnoreUpper.IsChecked = !AppState.SupportsCapitalChars(lang.Lcid);
    }

    private void BtnTestSound_Click(object sender, RoutedEventArgs e)
    {
        if (SoundCombo.SelectedItem is TextItem item) SoundService.Play(item.Code);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        AppSettings s = AppState.Settings;
        if (LangCombo.SelectedItem is LangItem lang)
        {
            if (!LanguageCatalog.IsSupportedSecondary(lang.Lcid))
            {
                Dialogs.Info(this, Loc.Get("AppName"), Loc.Get("MsgSecondaryNotAllowed"), DialogKind.Info);
                return;
            }
            s.SecondaryLang = lang.Lcid;
        }
        s.IgnoreUpperCase = ChkIgnoreUpper.IsChecked == true;
        s.IgnoreEnglishWhenReverse = ChkIgnoreEngReverse.IsChecked == true;
        if (TranslateLangCombo.SelectedItem is TextItem translate) s.TranslateToLang = translate.Code;
        s.TranslateBiDirectional = ChkBiDirectional.IsChecked == true;
        if (UiLangCombo.SelectedItem is TextItem uiLang) s.UiLanguage = uiLang.Code;
        if (ThemeCombo.SelectedItem is TextItem theme) s.Theme = theme.Code;
        s.FontScale = AppSettings.NormalizeFontScale(FontScaleSlider.Value / 100.0);
        s.AutoCheckUpdates = ChkAutoUpdate.IsChecked == true;
        if (OcrLangCombo.SelectedItem is TextItem ocrLang) s.OcrLanguage = ocrLang.Code;
        s.UseWindowsOcr = ChkWindowsOcr.IsChecked == true;

        s.IsMouseEnable = ChkMouse.IsChecked == true;
        if (MouseOpCombo.SelectedItem is OpItem mouseOp) s.MiddleMouseOperation = mouseOp.Op;
        s.IsClapsEnable = ChkClap.IsChecked == true;
        if (ClapOpCombo.SelectedItem is OpItem clapOp) s.ClapsOperation = clapOp.Op;
        s.ClapSensitivity = (int)Math.Round(ClapSensSlider.Value);
        s.ClapMaxGapMs = (int)Math.Round(ClapGapSlider.Value);

        s.ShowDesktopNotifications = ChkDesktopNotifications.IsChecked == true;
        s.ShowSplash = ChkSplash.IsChecked == true;
        s.ShowIndicatorsBar = ChkIndicators.IsChecked == true;
        s.ShowLanguageMarker = ChkMarker.IsChecked == true;
        s.UseWindowsVirtualChars = ChkVirtualApi.IsChecked == true;
        s.ReverseSpecialMode = ChkReverseModB.IsChecked == true;
        s.SoundEnable = ChkSound.IsChecked == true;
        if (SoundCombo.SelectedItem is TextItem sound) s.SoundName = sound.Code;

        bool wantStartup = ChkStartup.IsChecked == true;
        if (wantStartup != StartupService.IsEnabled())
        {
            if (!StartupService.SetEnabled(wantStartup))
                Dialogs.Info(this, Loc.Get("AppName"), Loc.Get("MsgStartupChangeFailed"), DialogKind.Warning);
        }
        else if (!wantStartup)
        {
            StartupService.RemoveMismatchedEntries();
        }
        s.RunAtStartup = StartupService.IsEnabled();

        AppState.SaveSettings();
        DialogResult = true;
        Close();
    }

    private void BtnRestore_Click(object sender, RoutedEventArgs e)
    {
        AppSettings s = AppState.Settings;
        s.Hotkeys = AppSettings.HotkeyDefaults();
        _hotkeysDirty = true;
        _loading = true;
        BuildHotkeyRows();
        LangCombo.SelectedItem = LangCombo.Items.OfType<LangItem>().FirstOrDefault(l => l.Lcid == LanguageCatalog.DefaultSecondaryLcid) ?? LangCombo.Items.OfType<LangItem>().FirstOrDefault();
        ChkIgnoreEngReverse.IsChecked = true;
        ChkBiDirectional.IsChecked = true;
        TranslateLangCombo.SelectedItem = TranslateLangCombo.Items.OfType<TextItem>().FirstOrDefault(t => t.Code == "fa");
        UiLangCombo.SelectedItem = UiLangCombo.Items.OfType<TextItem>().FirstOrDefault(t => t.Code == "fa");
        ThemeCombo.SelectedItem = ThemeCombo.Items.OfType<TextItem>().FirstOrDefault(t => t.Code == AppSettings.ThemeAmberNight);
        ChkAutoUpdate.IsChecked = false;
        OcrLangCombo.SelectedItem = OcrLangCombo.Items.OfType<TextItem>().FirstOrDefault(t => t.Code == AppSettings.OcrDefaultLanguage) ?? OcrLangCombo.Items.OfType<TextItem>().FirstOrDefault();
        ChkWindowsOcr.IsChecked = true;
        ChkIgnoreUpper.IsChecked = true;
        FontScaleSlider.Value = 100;
        UpdateFontScaleLabel();
        ChkMouse.IsChecked = false;
        MouseOpCombo.SelectedItem = _triggerOperations.FirstOrDefault(o => o.Op == Operation.ConvertLayout) ?? _triggerOperations[0];
        ChkClap.IsChecked = false;
        ClapOpCombo.SelectedItem = _triggerOperations.FirstOrDefault(o => o.Op == Operation.ConvertLayout) ?? _triggerOperations[0];
        ChkSplash.IsChecked = true;
        ChkDesktopNotifications.IsChecked = false;
        ChkIndicators.IsChecked = false;
        ChkMarker.IsChecked = false;
        ChkVirtualApi.IsChecked = false;
        ChkReverseModB.IsChecked = false;
        ChkSound.IsChecked = false;
        SoundCombo.SelectedItem = SoundCombo.Items.OfType<TextItem>().FirstOrDefault(t => t.Code == "sound3") ?? SoundCombo.Items.OfType<TextItem>().LastOrDefault();
        ClapSensSlider.Value = 55;
        ClapGapSlider.Value = 700;
        ChkStartup.IsChecked = StartupService.IsEnabled();
        _loading = false;
    }

    private bool HotkeysDiffer()
    {
        foreach (KeyValuePair<string, HotkeySetting> pair in AppState.Settings.Hotkeys)
        {
            if (!_originalHotkeys.TryGetValue(pair.Key, out HotkeySetting? original)) return true;
            if (original.Combined != pair.Value.Combined || original.Enabled != pair.Value.Enabled) return true;
        }
        return AppState.Settings.Hotkeys.Count != _originalHotkeys.Count;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void SettingsWindow_Closing(object? sender, CancelEventArgs e)
    {
        // X/Esc/Cancel: restore hotkeys that were saved immediately while editing the dialog.
        if (DialogResult == true) return;
        if (Application.Current is App app && app.ReallyExit) return;
        if (!_hotkeysDirty && !HotkeysDiffer()) return;
        AppState.Settings.Hotkeys = _originalHotkeys;
        AppState.SaveSettings();
    }
}
