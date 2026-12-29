using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using TypeFlow.App.Controls;
using TypeFlow.App.Localization;
using TypeFlow.App.Services;
using TypeFlow.Core;

namespace TypeFlow.App;

public partial class OcrWindow : ChromeWindow
{
    private BitmapSource? _image;
    private CancellationTokenSource? _cts;
    private CancellationTokenSource? _aiCts;
    private string? _aiUndoText;
    private int _aiRunId;
    private bool _busy;
    private bool _aiReady = true;
    private bool _loading = true;
    private bool _closed;
    private bool _updatingLanguages;
    private readonly List<string> _selectedLanguages = new();

    public OcrWindow()
    {
        InitializeComponent();
        EnableWindowMemory(WindowMemory.OcrKey);
        EnableContentAutoFit();
        string primary = OcrLanguages.Normalize(AppState.Settings.OcrLanguage);
        _selectedLanguages.Add(primary);
        if (!_selectedLanguages.Contains("en")) _selectedLanguages.Add("en");
        PopulateLanguages();
        _loading = false;
        OcrStatus.SetStatus(Loc.Get("Ready"), StatusKind.Info);
        Loc.LanguageChanged += OnLanguageChanged;
        CloudService.StateChanged += OnCloudStateChanged;
        AppState.SettingsChanged += OnAiSettingsChanged;
        RefreshAiState();
        Closing += (_, _) =>
        {
            _closed = true;
            try { _cts?.Cancel(); _cts?.Dispose(); } catch { }
            try { _aiCts?.Cancel(); _aiCts?.Dispose(); } catch { }
        };
        Closed += (_, _) =>
        {
            Loc.LanguageChanged -= OnLanguageChanged;
            CloudService.StateChanged -= OnCloudStateChanged;
            AppState.SettingsChanged -= OnAiSettingsChanged;
        };
        PreviewImage.Source = null;
        ImagePlaceholder.Visibility = Visibility.Visible;
    }

    public void SetImageFromCapture(BitmapSource image)
    {
        if (_closed) return;
        SetImage(image);
    }

    public void LoadDemo()
    {
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 620, 180));
            var text = new FormattedText("OCR sample 123", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 34, Brushes.Black, 1.0);
            dc.DrawText(text, new Point(28, 54));
            var text2 = new FormattedText("سلام دنیا 456", CultureInfo.GetCultureInfo("fa-IR"), FlowDirection.RightToLeft,
                new Typeface("Vazirmatn"), 34, Brushes.Black, 1.0);
            dc.DrawText(text2, new Point(300, 110));
        }
        var bitmap = new RenderTargetBitmap(620, 180, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        _image = bitmap;
        PreviewImage.Source = bitmap;
        ImagePlaceholder.Visibility = Visibility.Collapsed;
        ImageInfo.Text = Loc.Format("OcrImageInfo", Loc.Number(bitmap.PixelWidth), Loc.Number(bitmap.PixelHeight));
        ResultBox.Text = "سلام دنیا 456\r\nOCR sample 123";
        OcrStatus.SetStatus(Loc.Format("OcrDoneFormat", Loc.Number(420)), StatusKind.Success);
    }

    private void PopulateLanguages()
    {
        if (LanguageList.Children.Count == 0)
        {
            foreach (string code in OcrLanguages.Codes)
            {
                var box = new CheckBox
                {
                    Style = (Style)FindResource("DarkCheck"),
                    Tag = code,
                    // WCAG 2.5.8: 8 px between the 17 px rows keeps the 24 px target circles apart.
                    Margin = new Thickness(0, 0, 0, 8)
                };
                box.Checked += LanguageBox_Changed;
                box.Unchecked += LanguageBox_Changed;
                LanguageList.Children.Add(box);
            }
        }
        _updatingLanguages = true;
        foreach (CheckBox box in LanguageList.Children)
        {
            string code = (string)box.Tag;
            box.Content = UiText.TranslateLanguageName(code);
            box.IsChecked = _selectedLanguages.Contains(code);
        }
        _updatingLanguages = false;
        UpdateLanguageSummary();
    }

    private void LanguageBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingLanguages) return;
        if (sender is not CheckBox changed) return;
        string? code = changed.Tag as string;
        if (code is null) return;
        if (changed.IsChecked == true)
        {
            if (!_selectedLanguages.Contains(code)) _selectedLanguages.Add(code);
        }
        else
        {
            if (_selectedLanguages.Count <= 1)
            {
                _updatingLanguages = true;
                changed.IsChecked = true;
                _updatingLanguages = false;
                OcrStatus.SetStatus(Loc.Get("OcrNeedLanguage"), StatusKind.Error);
                return;
            }
            _selectedLanguages.Remove(code);
        }
        // A manual selection is an explicit override of automatic detection.
        ChkAutoDetect.IsChecked = false;
        UpdateLanguageSummary();
    }

    private void SetSelectedLanguages(IEnumerable<string> codes)
    {
        string? auto = ChkAutoDetect.IsChecked == true ? "auto" : null;
        _selectedLanguages.Clear();
        foreach (string code in codes)
        {
            string normalized = OcrLanguages.Normalize(code);
            if (!_selectedLanguages.Contains(normalized)) _selectedLanguages.Add(normalized);
        }
        if (_selectedLanguages.Count == 0) _selectedLanguages.Add(OcrLanguages.Normalize(AppState.Settings.OcrLanguage));
        _updatingLanguages = true;
        foreach (CheckBox box in LanguageList.Children)
            box.IsChecked = _selectedLanguages.Contains((string)box.Tag);
        _updatingLanguages = false;
        UpdateLanguageSummary();
        if (auto is not null) ChkAutoDetect.IsChecked = true;
    }

    private void UpdateLanguageSummary()
    {
        if (LanguageSummary is null) return;
        LanguageSummary.Text = _selectedLanguages.Count == 0
            ? "—"
            : string.Join(" + ", _selectedLanguages.Select(UiText.TranslateLanguageName));
    }

    private void BtnLanguages_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (LanguagePopup.IsOpen)
        {
            LanguagePopup.IsOpen = false;
            return;
        }
        LanguagePopup.IsOpen = true;
        // Move keyboard focus into the list so the picker is usable without a mouse.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() =>
        {
            if (!LanguagePopup.IsOpen || LanguageList.Children.Count == 0) return;
            CheckBox? target = LanguageList.Children.OfType<CheckBox>().FirstOrDefault(b => b.IsChecked == true)
                               ?? LanguageList.Children[0] as CheckBox;
            target?.Focus();
        }));
    }

    private void LanguagePopup_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            LanguagePopup.IsOpen = false;
            BtnLanguages.Focus();
            e.Handled = true;
            return;
        }
        if (e.Key is Key.Down or Key.Up && LanguageList.Children.Count > 0)
        {
            int index = LanguageList.Children.IndexOf(Keyboard.FocusedElement as UIElement);
            if (index < 0) index = 0;
            int next = Math.Clamp(e.Key == Key.Down ? index + 1 : index - 1, 0, LanguageList.Children.Count - 1);
            if (LanguageList.Children[next] is CheckBox box) box.Focus();
            e.Handled = true;
        }
    }

    private void OnLanguageChanged() => Dispatcher.BeginInvoke(() =>
    {
        if (!IsLoaded) return;
        bool wasLoading = _loading;
        _loading = true;
        PopulateLanguages();
        _loading = wasLoading;
        if (_image is not null)
            ImageInfo.Text = Loc.Format("OcrImageInfo", Loc.Number(_image.PixelWidth), Loc.Number(_image.PixelHeight));
    });

    private void OnCloudStateChanged() => Dispatcher.BeginInvoke(RefreshAiState);

    private void OnAiSettingsChanged() => Dispatcher.BeginInvoke(RefreshAiState);

    /// <summary>Enables the AI buttons only when AI can actually run and explains why when it cannot.</summary>
    private void RefreshAiState()
    {
        if (_closed) return;
        AiError? reason = CloudService.AiNotReadyReason();
        _aiReady = reason is null or AiError.ConsentRequired;
        string tip = _aiReady ? string.Empty : CloudService.DescribeAiError(new AiException(reason!.Value, "AI is not ready."));
        foreach (Button button in new[] { BtnAiExtract, BtnAiCleanup, BtnAiTranslate })
        {
            ToolTipService.SetShowOnDisabled(button, true);
            button.ToolTip = tip.Length == 0 ? null : tip;
            System.Windows.Automation.AutomationProperties.SetHelpText(button, tip);
            button.IsEnabled = !_busy && _aiReady;
        }
    }

    private void SetImage(BitmapSource image)
    {
        _image = image;
        PreviewImage.Source = image;
        ImagePlaceholder.Visibility = Visibility.Collapsed;
        ImageInfo.Text = Loc.Format("OcrImageInfo", Loc.Number(image.PixelWidth), Loc.Number(image.PixelHeight));
        ResultBox.Text = string.Empty;
        OcrStatus.SetStatus(Loc.Get("Ready"), StatusKind.Info);
    }

    private void BtnPickFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = Loc.Get("OcrPickFile"),
            Filter = Loc.Get("OcrImageFilter"),
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            SetImage(OcrService.LoadImageFile(dialog.FileName));
        }
        catch (OcrException ex)
        {
            OcrStatus.SetStatus(ErrorText(ex), StatusKind.Error);
        }
    }

    private void BtnClipboard_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!Clipboard.ContainsImage())
            {
                OcrStatus.SetStatus(Loc.Get("OcrClipboardEmpty"), StatusKind.Neutral);
                return;
            }
            BitmapSource? image = Clipboard.GetImage();
            if (image is null)
            {
                OcrStatus.SetStatus(Loc.Get("OcrClipboardEmpty"), StatusKind.Neutral);
                return;
            }
            image.Freeze();
            if (!OcrLanguages.IsValidImageSize(image.PixelWidth, image.PixelHeight))
                throw new OcrException(OcrError.TooLarge, "Image is too large.");
            SetImage(image);
        }
        catch (OcrException ex)
        {
            OcrStatus.SetStatus(ErrorText(ex), StatusKind.Error);
        }
        catch (Exception ex)
        {
            OcrStatus.SetStatus(Loc.Format("OcrErrorFormat", ex.Message), StatusKind.Error);
        }
    }

    private async void BtnScreen_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        try
        {
            BitmapSource? captured = await OcrCaptureService.CaptureRegionInteractiveAsync();
            if (captured is null)
            {
                OcrStatus.SetStatus(Loc.Get("OcrCaptureCancelled"), StatusKind.Neutral);
                return;
            }
            SetImage(captured);
        }
        catch (Exception ex)
        {
            OcrStatus.SetStatus(Loc.Get("OcrCaptureFailed") + " " + ex.Message, StatusKind.Error);
        }
    }

    private async void BtnExtract_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_image is null)
        {
            OcrStatus.SetStatus(Loc.Get("OcrNoImage"), StatusKind.Error);
            return;
        }
        bool autoDetect = ChkAutoDetect.IsChecked == true;
        List<string> languages = _selectedLanguages.ToList();
        SetBusy(true);
        OcrProgress.Visibility = Visibility.Visible;
        OcrStatus.SetStatus(Loc.Get("OcrExtracting"), StatusKind.Neutral);
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        try
        {
            OcrResult result = await OcrService.RecognizeAsync(_image, languages, autoDetect, AppState.Settings.OcrLanguage,
                _cts.Token, useWindowsOcr: AppState.Settings.UseWindowsOcr);
            if (_closed) return;
            List<string> used = result.LanguageCode.Split('+', StringSplitOptions.RemoveEmptyEntries).ToList();
            if (used.Count > 0) SetSelectedLanguages(used);
            ResultBox.Text = result.Text;
            string languageNames = string.Join(" + ", used.Select(UiText.TranslateLanguageName));
            string engineName = Loc.Get(result.Engine == "windows" ? "OcrEngineWindows" : "OcrEngineTesseract");
            if (string.IsNullOrWhiteSpace(result.Text) || OcrLanguageDetector.LooksLikeGarbage(result.Text))
                OcrStatus.SetStatus(Loc.Get("OcrNoTextFound"), StatusKind.Warning);
            else if (result.Confidence > 0 && result.Confidence < 70 && _aiReady)
                OcrStatus.SetStatus(Loc.Get("OcrLowQualityHint"), StatusKind.Warning);
            else
                OcrStatus.SetStatus(Loc.Format("OcrDoneWithLangFormat",
                    Loc.Number((long)Math.Round(result.Elapsed.TotalMilliseconds)),
                    Loc.Number((long)Math.Round(result.Confidence)), languageNames, engineName), StatusKind.Success);
        }
        catch (OcrException ex) when (ex.Code == OcrError.Cancelled)
        {
            if (!_closed) OcrStatus.SetStatus(Loc.Get("OcrErrorCancelled"), StatusKind.Warning);
        }
        catch (OcrException ex)
        {
            if (!_closed) OcrStatus.SetStatus(ErrorText(ex), StatusKind.Error);
        }
        catch (Exception ex)
        {
            if (!_closed) OcrStatus.SetStatus(Loc.Format("OcrErrorFormat", ex.Message), StatusKind.Error);
        }
        finally
        {
            if (!_closed)
            {
                SetBusy(false);
                OcrProgress.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void BtnStop_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        _aiCts?.Cancel();
        OcrStatus.SetStatus(Loc.Get("OcrErrorCancelled"), StatusKind.Warning);
    }

    private async void BtnAiCleanup_Click(object sender, RoutedEventArgs e) => await RunOcrAiAsync(AiTasks.CleanOcr);

    private async void BtnAiTranslate_Click(object sender, RoutedEventArgs e) => await RunOcrAiAsync(AiTasks.Translate);

    private async void BtnAiExtract_Click(object sender, RoutedEventArgs e) => await RunOcrAiExtractAsync();

    private async Task RunOcrAiExtractAsync()
    {
        if (_busy) return;
        if (_image is null)
        {
            OcrStatus.SetStatus(Loc.Get("OcrNoImage"), StatusKind.Error);
            return;
        }
        AiError? reason = CloudService.AiNotReadyReason();
        if (reason is AiError.MissingKey or AiError.CloudUnavailable or AiError.NotConfigured or AiError.NotSignedIn or AiError.AuthRequired)
        {
            OcrStatus.SetStatus(CloudService.DescribeAiError(new AiException(reason.Value, "AI is not ready.")), StatusKind.Error);
            return;
        }
        if (!CloudService.EnsureAiConsent(this))
        {
            OcrStatus.SetStatus(Loc.Get("AiErrorConsentRequired"), StatusKind.Error);
            return;
        }
        _aiCts?.Cancel();
        _aiCts?.Dispose();
        _aiCts = new CancellationTokenSource();
        int runId = ++_aiRunId;
        SetBusy(true);
        OcrStatus.SetStatus(Loc.Get("AiWorking"), StatusKind.Neutral);
        try
        {
            byte[] png = OcrImage.PrepareColorPng(_image, 1568);
            // _selectedLanguages always mirrors the languages in use (auto-detected or manual).
            string hint = string.Join("+", _selectedLanguages);
            AiResponse response = await CloudService.RunAiImageAsync(new AiVisionRequest(png, hint), _aiCts.Token);
            if (_closed || runId != _aiRunId) return;
            CloudService.AdoptSwitchedAiModel(response);
            _aiUndoText = ResultBox.Text;
            ResultBox.Text = response.Text;
            BtnUndoAi.Visibility = Visibility.Visible;
            OcrStatus.SetStatus(Loc.Format("AiDoneFormat", ProviderName(response.Provider), response.Model), StatusKind.Success);
        }
        catch (AiException ex)
        {
            if (runId == _aiRunId) OcrStatus.SetStatus(CloudService.DescribeAiError(ex), StatusKind.Error);
        }
        catch (OperationCanceledException)
        {
            if (runId == _aiRunId) OcrStatus.SetStatus(Loc.Get("OcrErrorCancelled"), StatusKind.Warning);
        }
        catch (Exception ex)
        {
            if (runId == _aiRunId) OcrStatus.SetStatus(Loc.Format("CloudCallFailedFormat", ex.Message), StatusKind.Error);
        }
        finally
        {
            if (!_closed && runId == _aiRunId) SetBusy(false);
        }
    }

    private static string ProviderName(string provider) => AiProviderText.Name(provider);

    private async Task RunOcrAiAsync(string task)
    {
        if (_busy) return;
        string text = ResultBox.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            OcrStatus.SetStatus(Loc.Get("AiErrorEmptyInput"), StatusKind.Error);
            return;
        }
        AiError? aiReason = CloudService.AiNotReadyReason();
        if (aiReason is AiError.MissingKey or AiError.CloudUnavailable or AiError.NotConfigured or AiError.NotSignedIn or AiError.AuthRequired)
        {
            OcrStatus.SetStatus(CloudService.DescribeAiError(new AiException(aiReason.Value, "AI is not ready.")), StatusKind.Error);
            return;
        }
        if (!CloudService.EnsureAiConsent(this))
        {
            OcrStatus.SetStatus(Loc.Get("AiErrorConsentRequired"), StatusKind.Error);
            return;
        }
        _aiCts?.Cancel();
        _aiCts?.Dispose();
        _aiCts = new CancellationTokenSource();
        int runId = ++_aiRunId;
        SetBusy(true);
        OcrStatus.SetStatus(Loc.Get("AiWorking"), StatusKind.Neutral);
        try
        {
            string? target = task == AiTasks.Translate
                ? WebLinks.TranslateTargetFor(text, AppState.Settings.TranslateToLang, AppState.Settings.TranslateBiDirectional)
                : null;
            var request = new AiRequest(task, text, target, null);
            AiResponse response = await CloudService.RunAiAsync(request, _aiCts.Token, (part, total) =>
            {
                if (total <= 1) return;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!_closed && runId == _aiRunId)
                        OcrStatus.SetStatus(Loc.Format("AiChunkProgressFormat", Loc.Number(part), Loc.Number(total)), StatusKind.Neutral);
                }));
            });
            if (_closed || runId != _aiRunId) return;
            CloudService.AdoptSwitchedAiModel(response);
            _aiUndoText = text;
            ResultBox.Text = response.Text;
            BtnUndoAi.Visibility = Visibility.Visible;
            OcrStatus.SetStatus(Loc.Format("AiDoneFormat", ProviderName(response.Provider), response.Model), StatusKind.Success);
        }
        catch (AiException ex)
        {
            if (runId == _aiRunId) OcrStatus.SetStatus(CloudService.DescribeAiError(ex), StatusKind.Error);
        }
        catch (OperationCanceledException)
        {
            if (runId == _aiRunId) OcrStatus.SetStatus(Loc.Get("OcrErrorCancelled"), StatusKind.Warning);
        }
        catch (Exception ex)
        {
            if (runId == _aiRunId) OcrStatus.SetStatus(Loc.Format("CloudCallFailedFormat", ex.Message), StatusKind.Error);
        }
        finally
        {
            if (!_closed && runId == _aiRunId) SetBusy(false);
        }
    }

    private void BtnUndoAi_Click(object sender, RoutedEventArgs e)
    {
        if (_aiUndoText is null) return;
        ResultBox.Text = _aiUndoText;
        _aiUndoText = null;
        BtnUndoAi.Visibility = Visibility.Collapsed;
        OcrStatus.SetStatus(Loc.Get("OcrAiUndone"), StatusKind.Success);
    }

    private void BtnCopy_Click(object sender, RoutedEventArgs e)
    {
        string text = ResultBox.Text ?? string.Empty;
        if (text.Length == 0) return;
        bool copied = ClipboardService.SetClipboardText(text);
        OcrStatus.SetStatus(copied ? Loc.Get("OcrCopied") : Loc.Get("ClipClipboardUnavailable"), copied ? StatusKind.Success : StatusKind.Error);
    }

    private void BtnToWorkspace_Click(object sender, RoutedEventArgs e)
    {
        string text = ResultBox.Text ?? string.Empty;
        if (text.Length == 0) return;
        if (Application.Current is App app)
        {
            app.SendTextToWorkspace(text);
            OcrStatus.SetStatus(Loc.Get("OcrSentToWorkspace"), StatusKind.Success);
        }
    }

    private void BtnQr_Click(object sender, RoutedEventArgs e)
    {
        string text = ResultBox.Text ?? string.Empty;
        if (text.Length == 0) return;
        new QrWindow(text).Show();
    }

    private void BtnSaveText_Click(object sender, RoutedEventArgs e)
    {
        string text = ResultBox.Text ?? string.Empty;
        if (text.Length == 0) return;
        var dialog = new SaveFileDialog
        {
            Title = Loc.Get("OcrSaveDialogTitle"),
            Filter = Loc.Get("OcrTextFilter"),
            DefaultExt = ".txt",
            AddExtension = true,
            FileName = "typefixer-ocr.txt"
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, text, new UTF8Encoding(false));
            OcrStatus.SetStatus(Loc.Get("OcrSaved"), StatusKind.Success);
        }
        catch (Exception ex)
        {
            OcrStatus.SetStatus(Loc.Format("OcrErrorFormat", ex.Message), StatusKind.Error);
        }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private void SetBusy(bool busy)
    {
        _busy = busy;
        BtnPickFile.IsEnabled = !busy;
        BtnClipboard.IsEnabled = !busy;
        BtnScreen.IsEnabled = !busy;
        BtnExtract.IsEnabled = !busy;
        BtnLanguages.IsEnabled = !busy;
        ChkAutoDetect.IsEnabled = !busy;
        BtnAiExtract.IsEnabled = !busy && _aiReady;
        BtnAiCleanup.IsEnabled = !busy && _aiReady;
        BtnAiTranslate.IsEnabled = !busy && _aiReady;
        BtnUndoAi.IsEnabled = !busy && _aiUndoText is not null;
        BtnStop.IsEnabled = busy;
    }

    private static string ErrorText(OcrException ex) => ex.Code switch
    {
        OcrError.UnsupportedLanguage => Loc.Get("OcrErrorUnsupportedLanguage"),
        OcrError.InvalidImage => Loc.Get("OcrErrorInvalidImage"),
        OcrError.TooLarge => Loc.Get("OcrErrorTooLarge"),
        OcrError.AssetsMissing => Loc.Get("OcrErrorAssetsMissing"),
        OcrError.NativeUnavailable => Loc.Get("OcrErrorNative"),
        OcrError.EngineFailed => Loc.Get("OcrErrorEngine"),
        OcrError.Cancelled => Loc.Get("OcrErrorCancelled"),
        _ => Loc.Get("OcrErrorEngine")
    };
}
