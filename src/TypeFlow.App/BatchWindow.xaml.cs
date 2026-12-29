using System.Text;
using System.Windows;
using Microsoft.Win32;
using TypeFlow.App.Controls;
using TypeFlow.App.Localization;
using TypeFlow.App.Services;
using TypeFlow.Core;
using MessageBox = System.Windows.MessageBox;

namespace TypeFlow.App;

public partial class BatchWindow : ChromeWindow
{
    private sealed class ChoiceItem
    {
        public string Code { get; init; } = "";
        public string Name { get; init; } = "";
        public override string ToString() => Name;
    }

    private readonly List<string> _selected = new();
    private CancellationTokenSource? _cts;
    private bool _running;
    private bool _loading = true;
    private bool _outputTouched;
    private string _lastOutput = "";

    public BatchWindow()
    {
        InitializeComponent();
        EnableWindowMemory(WindowMemory.BatchKey);
        EnableContentAutoFit();
        ModeCombo.ItemContainerStyle = (Style)FindResource("DarkComboItem");
        EncodingCombo.ItemContainerStyle = (Style)FindResource("DarkComboItem");
        PopulateCombos();
        LoadValues();
        _loading = false;
        SetPreviewPlaceholder();
        UpdateInputsText();
        BatchStatus.SetStatus(Loc.Get("Ready"), StatusKind.Info);
        Loc.LanguageChanged += OnLanguageChanged;
        Closing += BatchWindow_Closing;
        Closed += (_, _) =>
        {
            Loc.LanguageChanged -= OnLanguageChanged;
            try { _cts?.Cancel(); _cts?.Dispose(); } catch { }
        };
    }

    public void LoadDemo()
    {
        _selected.Clear();
        InputsText.Text = Loc.Format("BatchInputsFormat", Loc.Number(3), "subtitle.srt · notes.txt · article.md");
        OutputBox.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "TypeFixer-Converted");
        PreviewBox.Text = "1\r\n00:00:01,000 --> 00:00:02,500\r\nسلام دنیا\r\n\r\n2\r\n00:00:03,000 --> 00:00:04,000\r\nسلام";
        BatchStatus.SetStatus(Loc.Format("BatchSummaryFormat", Loc.Number(2), Loc.Number(1), Loc.Number(0)), StatusKind.Neutral);
        ResultsList.Items.Add("subtitle.srt — " + Loc.Get("BatchStatusConverted"));
        ResultsList.Items.Add("notes.txt — " + Loc.Get("BatchStatusConverted"));
        ResultsList.Items.Add("blob.bin — " + Loc.Get("BatchStatusSkippedUnsupported"));
        BatchProgressBar.Value = 100;
        BtnOpenOutput.IsEnabled = true;
    }

    private void PopulateCombos()
    {
        string modeCode = (ModeCombo.SelectedItem as ChoiceItem)?.Code ?? "layout";
        string encodingCode = (EncodingCombo.SelectedItem as ChoiceItem)?.Code ?? "auto";
        ModeCombo.ItemsSource = new List<ChoiceItem>
        {
            new() { Code = "layout", Name = Loc.Get("BatchModeLayout") },
            new() { Code = "reverse", Name = Loc.Get("BatchModeReverse") },
            new() { Code = "case", Name = Loc.Get("BatchModeCase") }
        };
        EncodingCombo.ItemsSource = new List<ChoiceItem>
        {
            new() { Code = "auto", Name = Loc.Get("BatchEncodingAuto") },
            new() { Code = "utf-8", Name = Loc.Get("BatchEncodingUtf8") },
            new() { Code = "windows-1256", Name = Loc.Get("BatchEncoding1256") },
            new() { Code = "windows-1251", Name = Loc.Get("BatchEncoding1251") },
            new() { Code = "windows-1252", Name = Loc.Get("BatchEncoding1252") },
            new() { Code = "utf-16", Name = Loc.Get("BatchEncodingUtf16") }
        };
        ModeCombo.SelectedItem = ModeCombo.Items.OfType<ChoiceItem>().FirstOrDefault(i => i.Code == modeCode);
        EncodingCombo.SelectedItem = EncodingCombo.Items.OfType<ChoiceItem>().FirstOrDefault(i => i.Code == encodingCode);
    }

    private void LoadValues()
    {
        SelectCombo(ModeCombo, "layout");
        SelectCombo(EncodingCombo, "auto");
    }

    private static void SelectCombo(System.Windows.Controls.ComboBox combo, string code)
    {
        combo.SelectedItem = combo.Items.OfType<ChoiceItem>().FirstOrDefault(i => i.Code == code)
                             ?? combo.Items.OfType<ChoiceItem>().FirstOrDefault();
    }

    private void OnLanguageChanged() => Dispatcher.BeginInvoke(() =>
    {
        if (!IsLoaded) return;
        bool wasLoading = _loading;
        _loading = true;
        PopulateCombos();
        UpdateInputsText();
        if (_selected.Count == 0) SetPreviewPlaceholder();
        if (!_running) BatchStatus.SetStatus(Loc.Get("Ready"), StatusKind.Info);
        _loading = wasLoading;
    });

    private void BtnPickFiles_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = Loc.Get("BatchPickFiles"),
            Filter = Loc.Get("BatchFileFilter"),
            Multiselect = true,
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true) return;
        _selected.Clear();
        _selected.AddRange(dialog.FileNames);
        SuggestOutputIfNeeded();
        UpdateInputsText();
        UpdatePreview();
    }

    private void BtnPickFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = Loc.Get("BatchPickFolder"),
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true) return;
        _selected.Clear();
        _selected.Add(dialog.FolderName);
        SuggestOutputIfNeeded();
        UpdateInputsText();
        UpdatePreview();
    }

    private void BtnPickOutput_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = Loc.Get("BatchOutput"),
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true) return;
        OutputBox.Text = dialog.FolderName;
        _outputTouched = true;
    }

    private void SuggestOutputIfNeeded()
    {
        if (_outputTouched || _selected.Count == 0) return;
        string first = _selected[0];
        string baseDir;
        if (Directory.Exists(first))
            baseDir = Path.GetDirectoryName(first.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? first;
        else
            baseDir = Path.GetDirectoryName(first) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(baseDir)) baseDir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        OutputBox.Text = Path.Combine(baseDir, "TypeFixer-Converted");
    }

    private void UpdateInputsText()
    {
        if (_selected.Count == 0)
        {
            InputsText.Text = Loc.Get("BatchInputsEmpty");
            return;
        }
        string names = string.Join(" · ", _selected.Take(3).Select(p =>
            Directory.Exists(p) ? Path.GetFileName(p.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) : Path.GetFileName(p)));
        if (_selected.Count > 3) names += " …";
        InputsText.Text = Loc.Format("BatchInputsFormat", Loc.Number(_selected.Count), names);
    }

    private void SetPreviewPlaceholder()
    {
        PreviewBox.Text = Loc.Get("BatchPreviewEmpty");
    }

    private void ModeCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => OnOptionChanged();
    private void EncodingCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => OnOptionChanged();
    private void ChkRecursive_Changed(object sender, RoutedEventArgs e) => OnOptionChanged();

    private void OnOptionChanged()
    {
        if (_loading) return;
        UpdatePreview();
    }

    private BatchOptions BuildOptions()
    {
        var modeItem = ModeCombo.SelectedItem as ChoiceItem;
        BatchMode mode = modeItem?.Code switch
        {
            "reverse" => BatchMode.Reverse,
            "case" => BatchMode.UpperLower,
            _ => BatchMode.ConvertLayout
        };
        var encItem = EncodingCombo.SelectedItem as ChoiceItem;
        return new BatchOptions
        {
            Mode = mode,
            Converter = AppState.Converter,
            IgnoreEnglishWhenReverse = AppState.Settings.IgnoreEnglishWhenReverse,
            EncodingName = encItem?.Code ?? "auto",
            OverwriteOriginals = ChkOverwrite.IsChecked == true,
            IncludeSubdirectories = ChkRecursive.IsChecked == true,
            LegacyCodePage = AppState.LegacyCodePageForLanguage()
        };
    }

    private string? FirstSupportedFile()
    {
        foreach (string path in _selected)
        {
            if (File.Exists(path) && BatchConversionService.IsSupportedExtension(path)) return path;
            if (!Directory.Exists(path)) continue;
            try
            {
                var option = new EnumerationOptions
                {
                    RecurseSubdirectories = ChkRecursive.IsChecked == true,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint
                };
                string? found = Directory.EnumerateFiles(path, "*", option)
                    .FirstOrDefault(BatchConversionService.IsSupportedExtension);
                if (found is not null) return found;
            }
            catch { }
        }
        return null;
    }

    private void UpdatePreview()
    {
        try
        {
            string? file = FirstSupportedFile();
            if (file is null)
            {
                SetPreviewPlaceholder();
                return;
            }
            var info = new FileInfo(file);
            if (info.Length > 2 * 1024 * 1024)
            {
                PreviewBox.Text = Loc.Get("BatchPreviewTooLarge");
                return;
            }
            byte[] bytes = File.ReadAllBytes(file);
            var options = BuildOptions();
            (string text, _, _) = TextFileEncoding.Decode(bytes, options.EncodingName, options.LegacyCodePage);
            if (text.IndexOf('\0') >= 0)
            {
                PreviewBox.Text = Loc.Format("BatchPreviewError", Loc.Get("BatchStatusSkippedBinary"));
                return;
            }
            string converted = BatchConversionService.ConvertContent(file, text, options);
            PreviewBox.Text = converted.Length > 1800 ? converted[..1800] + "…" : converted;
        }
        catch (Exception ex)
        {
            PreviewBox.Text = Loc.Format("BatchPreviewError", ex.Message);
        }
    }

    private async void BtnRun_Click(object sender, RoutedEventArgs e)
    {
        if (_running) return;
        if (_selected.Count == 0)
        {
            BatchStatus.SetStatus(Loc.Get("BatchNeedInputs"), StatusKind.Error);
            return;
        }
        BatchOptions options = BuildOptions();
        string outputDir = OutputBox.Text?.Trim() ?? "";
        if (!options.OverwriteOriginals && outputDir.Length == 0)
        {
            BatchStatus.SetStatus(Loc.Get("BatchNeedOutput"), StatusKind.Error);
            return;
        }
        if (options.OverwriteOriginals &&
            !Dialogs.Confirm(this, Loc.Get("BatchTitle"), Loc.Get("BatchOverwriteConfirm"), DialogKind.Warning, danger: true))
            return;

        _running = true;
        SetBusy(true);
        ResultsList.Items.Clear();
        BatchProgressBar.Value = 0;
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        BatchStatus.SetStatus(Loc.Get("BatchRunning"), StatusKind.Neutral);
        try
        {
            List<BatchInputFile> files = await Task.Run(() =>
                BatchConversionService.ExpandInputs(_selected, options.IncludeSubdirectories));
            if (files.Count == 0)
            {
                BatchStatus.SetStatus(Loc.Get("BatchNeedInputs"), StatusKind.Error);
                return;
            }
            int total = files.Count;
            var progress = new Progress<BatchProgress>(p =>
            {
                BatchProgressBar.Value = p.Total == 0 ? 0 : p.Processed * 100.0 / p.Total;
                if (p.Processed < p.Total) BatchStatus.SetStatus($"{Loc.Number(p.Processed + 1)} / {Loc.Number(p.Total)} — {Path.GetFileName(p.CurrentPath)}", StatusKind.Neutral);
            });
            BatchReport report = await Task.Run(() =>
                new BatchConversionService().Run(files, outputDir, options, progress, _cts.Token));
            BatchProgressBar.Value = report.Cancelled ? BatchProgressBar.Value : 100;
            foreach (BatchFileResult result in report.Results)
                ResultsList.Items.Add(Path.GetFileName(result.SourcePath) + " — " + StatusText(result));
            string summary = Loc.Format("BatchSummaryFormat", Loc.Number(report.Converted), Loc.Number(report.Skipped), Loc.Number(report.Failed));
            BatchStatus.SetStatus(report.Cancelled ? summary + " · " + Loc.Get("BatchCancelled") : summary, StatusKind.Warning);
            if (!options.OverwriteOriginals && Directory.Exists(outputDir))
            {
                _lastOutput = Path.GetFullPath(outputDir);
                BtnOpenOutput.IsEnabled = true;
            }
            else if (options.OverwriteOriginals)
            {
                BtnOpenOutput.IsEnabled = _selected.Count > 0 && Directory.Exists(Path.GetDirectoryName(_selected[0]) ?? "");
                _lastOutput = _selected.Count > 0 ? (Path.GetDirectoryName(_selected[0]) ?? "") : "";
            }
        }
        catch (Exception ex)
        {
            BatchStatus.SetStatus(Loc.Format("BatchPreviewError", ex.Message), StatusKind.Error);
        }
        finally
        {
            _running = false;
            SetBusy(false);
        }
    }

    private void BtnStop_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        BatchStatus.SetStatus(Loc.Get("BatchCancelled"), StatusKind.Warning);
    }

    private void BtnOpenOutput_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_lastOutput) || !Directory.Exists(_lastOutput)) return;
        OperationRunner.OpenFolder(_lastOutput);
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private void BatchWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_running) return;
        e.Cancel = true;
        _cts?.Cancel();
        BatchStatus.SetStatus(Loc.Get("BatchCancelled"), StatusKind.Warning);
    }

    private void SetBusy(bool busy)
    {
        BtnPickFiles.IsEnabled = !busy;
        BtnPickFolder.IsEnabled = !busy;
        BtnPickOutput.IsEnabled = !busy;
        ModeCombo.IsEnabled = !busy;
        EncodingCombo.IsEnabled = !busy;
        ChkRecursive.IsEnabled = !busy;
        ChkOverwrite.IsEnabled = !busy;
        BtnRun.IsEnabled = !busy;
        BtnStop.IsEnabled = busy;
        BtnClose.IsEnabled = !busy;
    }

    private static string StatusText(BatchFileResult result)
    {
        if (result.Status == BatchFileStatus.Converted) return Loc.Get("BatchStatusConverted");
        return result.Reason switch
        {
            BatchReason.UnsupportedExtension => Loc.Get("BatchStatusSkippedUnsupported"),
            BatchReason.TooLarge => Loc.Get("BatchStatusSkippedTooLarge"),
            BatchReason.Binary => Loc.Get("BatchStatusSkippedBinary"),
            BatchReason.ReadFailed => Loc.Get("BatchStatusFailedRead"),
            BatchReason.DecodeFailed => Loc.Get("BatchStatusFailedDecode"),
            BatchReason.EncodeFailed => Loc.Get("BatchStatusFailedEncode"),
            BatchReason.WriteFailed => Loc.Get("BatchStatusFailedWrite"),
            BatchReason.Cancelled => Loc.Get("BatchCancelled"),
            _ => Loc.Get("BatchStatusFailedOther")
        };
    }
}
