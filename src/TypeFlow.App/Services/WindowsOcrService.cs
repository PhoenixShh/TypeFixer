using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Windows.Media.Imaging;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using TypeFlow.Core;

namespace TypeFlow.App.Services;

public sealed record WindowsOcrCandidate(string Text, string LanguageCode, double Score, TimeSpan Elapsed);

/// <summary>
/// Optional second local OCR engine using the OCR recognizers built into Windows 10 2004+/11.
/// It is used only when the requested OCR language pack is installed; otherwise callers fall back
/// to Tesseract. No image leaves the machine.
/// </summary>
public static class WindowsOcrService
{
    private static readonly object LanguageGate = new();
    private static Dictionary<string, Language>? _available;

    private static readonly Dictionary<string, string> PreferredTags = new(StringComparer.OrdinalIgnoreCase)
    {
        ["fa"] = "fa-IR",
        ["en"] = "en-US",
        ["ar"] = "ar-SA",
        ["ru"] = "ru-RU",
        ["de"] = "de-DE",
        ["fr"] = "fr-FR",
        ["es"] = "es-ES",
        ["tr"] = "tr-TR",
        ["zh"] = "zh-Hans-CN"
    };

    public static bool IsSupportedOnThisSystem =>
        OperatingSystem.IsWindows() && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041);

    public static int MaxImageDimension
    {
        get
        {
            try { return (int)OcrEngine.MaxImageDimension; }
            catch { return 2600; }
        }
    }

    public static IReadOnlyList<string> AvailableLanguageCodes()
    {
        if (!IsSupportedOnThisSystem) return Array.Empty<string>();
        var result = new List<string>();
        foreach (string code in OcrLanguages.Codes)
        {
            if (ResolveLanguage(code) is not null) result.Add(code);
        }
        return result;
    }

    /// <summary>
    /// Runs the installed Windows recognizers that match the content script. <paramref name="expectedLanguages"/>
    /// is the language set chosen for the image (e.g. "fa+en"); candidates are scored against it, not
    /// against the engine's own language, and engines of an unrelated script are skipped.
    /// </summary>
    public static async Task<WindowsOcrCandidate?> TryRecognizeAsync(
        byte[] pngBytes,
        IReadOnlyList<string> languages,
        CancellationToken cancellationToken = default,
        string? expectedLanguages = null)
    {
        if (!IsSupportedOnThisSystem || pngBytes is null || pngBytes.Length == 0) return null;
        var stopwatch = Stopwatch.StartNew();
        try
        {
            string scoringLanguages = string.IsNullOrWhiteSpace(expectedLanguages)
                ? string.Join("+", languages)
                : expectedLanguages;
            OcrScript expected = OcrCandidateScorer.ExpectedScript(scoringLanguages);
            var engines = new List<(string Code, OcrEngine Engine)>();
            foreach (string raw in languages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string code = OcrLanguages.Normalize(raw);
                if (engines.Any(e => e.Code == code)) continue;
                if (expected != OcrScript.None && (OcrCandidateScorer.ExpectedScript(code) & expected) == 0) continue;
                Language? language = ResolveLanguage(code);
                if (language is null) continue;
                OcrEngine? engine = OcrEngine.TryCreateFromLanguage(language);
                if (engine is not null) engines.Add((code, engine));
                if (engines.Count >= 3) break;
            }
            if (engines.Count == 0) return null;

            using SoftwareBitmap bitmap = await DecodeAsync(pngBytes).ConfigureAwait(false);
            WindowsOcrCandidate? best = null;
            foreach ((string code, OcrEngine engine) in engines)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Windows.Media.Ocr.OcrResult result = await engine.RecognizeAsync(bitmap).AsTask().ConfigureAwait(false);
                string text = NormalizeText(result);
                if (string.IsNullOrWhiteSpace(text)) continue;
                double score = OcrCandidateScorer.Score(text, scoringLanguages, confidence: 0);
                var candidate = new WindowsOcrCandidate(text, code, score, stopwatch.Elapsed);
                if (best is null || candidate.Score > best.Score) best = candidate;
            }
            return best;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Windows OCR is a best-effort fallback; missing packs or WinRT failures must not break OCR.
            return null;
        }
    }

    private static async Task<SoftwareBitmap> DecodeAsync(byte[] pngBytes)
    {
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream))
        {
            writer.WriteBytes(pngBytes);
            await writer.StoreAsync().AsTask().ConfigureAwait(false);
            writer.DetachStream();
        }
        stream.Seek(0);
        Windows.Graphics.Imaging.BitmapDecoder decoder =
            await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream).AsTask().ConfigureAwait(false);
        int max = (int)OcrEngine.MaxImageDimension;
        if (decoder.PixelWidth > max || decoder.PixelHeight > max)
        {
            double scale = Math.Min(1.0, max / (double)Math.Max(decoder.PixelWidth, decoder.PixelHeight));
            var transform = new BitmapTransform
            {
                ScaledWidth = Math.Max(1, (uint)Math.Floor(decoder.PixelWidth * scale)),
                ScaledHeight = Math.Max(1, (uint)Math.Floor(decoder.PixelHeight * scale)),
                InterpolationMode = BitmapInterpolationMode.Fant
            };
            return await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
                ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask().ConfigureAwait(false);
        }
        return await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied)
            .AsTask().ConfigureAwait(false);
    }

    private static string NormalizeText(Windows.Media.Ocr.OcrResult result)
    {
        var lines = new List<(double Top, double Left, string Text)>();
        foreach (OcrLine line in result.Lines)
        {
            string text = StripBidi(line.Text ?? string.Empty).Trim();
            if (text.Length == 0) continue;
            double top = double.MaxValue;
            double left = double.MaxValue;
            foreach (OcrWord word in line.Words)
            {
                top = Math.Min(top, word.BoundingRect.Top);
                left = Math.Min(left, word.BoundingRect.Left);
            }
            if (top == double.MaxValue) top = 0;
            if (left == double.MaxValue) left = 0;
            lines.Add((top, left, text));
        }
        if (lines.Count == 0) return string.Empty;
        // Bucket by 8px rows first so the ordering is transitive (a tolerance-based comparator can throw).
        lines.Sort((a, b) =>
        {
            int bucketA = (int)Math.Floor(a.Top / 8.0);
            int bucketB = (int)Math.Floor(b.Top / 8.0);
            int byBucket = bucketA.CompareTo(bucketB);
            return byBucket != 0 ? byBucket : a.Left.CompareTo(b.Left);
        });
        return string.Join(Environment.NewLine, lines.Select(l => l.Text));
    }

    private static string StripBidi(string line)
    {
        var builder = new StringBuilder(line.Length);
        foreach (char c in line)
        {
            if (c is '\u200E' or '\u200F' or '\u202A' or '\u202B' or '\u202C' or '\u202D' or '\u202E'
                or '\u2066' or '\u2067' or '\u2068' or '\u2069')
                continue;
            builder.Append(c);
        }
        return builder.ToString();
    }

    private static Language? ResolveLanguage(string code)
    {
        if (!IsSupportedOnThisSystem || !PreferredTags.TryGetValue(code, out string? preferred)) return null;
        try
        {
            Dictionary<string, Language> available = GetAvailable();
            if (available.TryGetValue(preferred, out Language? exact)) return exact;
            string prefix = preferred.Split('-')[0];
            foreach (KeyValuePair<string, Language> pair in available)
            {
                if (pair.Key.Equals(preferred, StringComparison.OrdinalIgnoreCase) ||
                    pair.Key.StartsWith(prefix + "-", StringComparison.OrdinalIgnoreCase))
                    return pair.Value;
            }
        }
        catch
        {
            // Unsupported OS/API state.
        }
        return null;
    }

    private static Dictionary<string, Language> GetAvailable()
    {
        lock (LanguageGate)
        {
            if (_available is not null) return _available;
            var map = new Dictionary<string, Language>(StringComparer.OrdinalIgnoreCase);
            foreach (Language language in OcrEngine.AvailableRecognizerLanguages)
            {
                if (!string.IsNullOrWhiteSpace(language.LanguageTag)) map[language.LanguageTag] = language;
            }
            _available = map;
            return map;
        }
    }
}
