using System.Windows;
using System.Windows.Media.Imaging;
using TypeFlow.Core;

namespace TypeFlow.App.Services;

/// <summary>
/// Shared interactive screen-region capture used by the OCR window button and the global OCR shortcut.
/// Every TypeFlow window is hidden while the picker is open so the captured image never contains the app.
/// </summary>
public static class OcrCaptureService
{
    public static async Task<BitmapSource?> CaptureRegionInteractiveAsync()
    {
        var hidden = new List<Window>();
        foreach (Window window in Application.Current.Windows)
        {
            if (!window.IsVisible || window is OcrRegionWindow) continue;
            try
            {
                window.Hide();
                hidden.Add(window);
            }
            catch
            {
                // A window that cannot be hidden is left alone; the picker still remains usable.
            }
        }

        await Task.Delay(180);
        try
        {
            var picker = new OcrRegionWindow();
            if (picker.ShowDialog() != true || !picker.Captured) return null;
            await Task.Delay(120);
            return Capture(picker.SelectedScreenRect);
        }
        finally
        {
            foreach (Window window in hidden)
            {
                try { window.Show(); } catch { }
            }
        }
    }

    private static BitmapSource? Capture(Rect rect)
    {
        int width = (int)Math.Round(rect.Width);
        int height = (int)Math.Round(rect.Height);
        if (width < 2 || height < 2 || !OcrLanguages.IsValidImageSize(width, height)) return null;
        try
        {
            using var bitmap = new System.Drawing.Bitmap(width, height);
            using (System.Drawing.Graphics graphics = System.Drawing.Graphics.FromImage(bitmap))
                graphics.CopyFromScreen((int)Math.Round(rect.Left), (int)Math.Round(rect.Top), 0, 0,
                    new System.Drawing.Size(width, height), System.Drawing.CopyPixelOperation.SourceCopy);
            using var stream = new MemoryStream();
            bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
            return OcrImage.LoadFromPng(stream.ToArray());
        }
        catch
        {
            return null;
        }
    }
}
