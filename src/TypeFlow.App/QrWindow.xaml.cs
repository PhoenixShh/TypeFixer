using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TypeFlow.App.Controls;
using TypeFlow.App.Localization;
using TypeFlow.App.Services;
using TypeFlow.Core;

namespace TypeFlow.App;

public partial class QrWindow : ChromeWindow
{
    private readonly string _text;
    private bool _started;
    private string _infoMode = "loading";
    private string _infoDetail = "";
    private int _qrVersion;
    private int _qrSize;

    public QrWindow(string text)
    {
        InitializeComponent();
        EnableWindowMemory(WindowMemory.QrKey);
        EnableContentAutoFit();
        _text = text ?? string.Empty;
        QrTextBox.Text = _text;
        BtnSave.IsEnabled = false;
        UpdateInfoText();
        Loaded += OnLoaded;
        Loc.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) => Loc.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged() => Dispatcher.BeginInvoke(UpdateInfoText);

    private void UpdateInfoText()
    {
        InfoText.Text = _infoMode switch
        {
            "loaded" => Loc.Format("QrInfoFormat", Loc.Number(_qrVersion), Loc.Number(_qrSize), Loc.Number(_qrSize)),
            "error" => Loc.Format("QrErrorFormat", _infoDetail),
            "saved" => Loc.Format("QrSavedFormat", _infoDetail),
            "savefailed" => Loc.Format("QrSaveFailedFormat", _infoDetail),
            "copied" => Loc.Get("QrCopied"),
            _ => Loc.Get("QrLoading")
        };
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_started) return;
        _started = true;
        try
        {
            var result = await Task.Run(() =>
            {
                QrCodeMatrix matrix = QrCodeEncoder.EncodeText(_text);
                return (matrix.Version, matrix.Size, Bitmap: RenderMatrix(matrix, 320));
            });
            if (!IsLoaded) return;
            QrImage.Source = result.Bitmap;
            BtnSave.IsEnabled = true;
            _qrVersion = result.Version;
            _qrSize = result.Size;
            _infoMode = "loaded";
            _infoDetail = "";
            UpdateInfoText();
        }
        catch (Exception ex)
        {
            if (!IsLoaded) return;
            _infoMode = "error";
            _infoDetail = ex is ArgumentException ? Loc.Get("QrTooLong") : ex.Message;
            UpdateInfoText();
        }
    }

    private static BitmapSource RenderMatrix(QrCodeMatrix matrix, int target)
    {
        const int quiet = 4;
        int modules = matrix.Size + quiet * 2;
        int scale = Math.Max(2, target / modules);
        int size = modules * scale;
        int stride = size * 4;
        byte[] pixels = new byte[stride * size];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 255; pixels[i + 1] = 255; pixels[i + 2] = 255; pixels[i + 3] = 255;
        }
        for (int my = 0; my < matrix.Size; my++)
        {
            for (int mx = 0; mx < matrix.Size; mx++)
            {
                if (!matrix.IsDark(mx, my)) continue;
                int x0 = (mx + quiet) * scale;
                int y0 = (my + quiet) * scale;
                for (int y = y0; y < y0 + scale; y++)
                {
                    int row = y * stride;
                    for (int x = x0; x < x0 + scale; x++)
                    {
                        int idx = row + x * 4;
                        pixels[idx] = 0; pixels[idx + 1] = 0; pixels[idx + 2] = 0; pixels[idx + 3] = 255;
                    }
                }
            }
        }
        BitmapSource bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        bitmap.Freeze();
        return bitmap;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (QrImage.Source is not BitmapSource bitmap) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = "typefixer-qr.png",
            Filter = Loc.Get("QrSaveFilter"),
            Title = Loc.Get("QrSaveDialogTitle")
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            using FileStream stream = File.Create(dialog.FileName);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            encoder.Save(stream);
            _infoMode = "saved";
            _infoDetail = dialog.FileName;
            UpdateInfoText();
        }
        catch (Exception ex)
        {
            _infoMode = "savefailed";
            _infoDetail = ex.Message;
            UpdateInfoText();
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (!ClipboardService.SetClipboardText(_text)) return;
        _infoMode = "copied";
        _infoDetail = "";
        UpdateInfoText();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
