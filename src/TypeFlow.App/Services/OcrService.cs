using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Tesseract;
using TypeFlow.Core;

namespace TypeFlow.App.Services;

public enum OcrError
{
    UnsupportedLanguage,
    InvalidImage,
    TooLarge,
    AssetsMissing,
    NativeUnavailable,
    EngineFailed,
    Cancelled
}

public sealed class OcrException : Exception
{
    public OcrError Code { get; }
    public OcrException(OcrError code, string message, Exception? inner = null) : base(message, inner) => Code = code;
}

public sealed record OcrResult(string Text, string LanguageCode, TimeSpan Elapsed, double Confidence = 0, string Engine = "tesseract");

public sealed record OcrVariant(string Name, byte[] Png, int Width, int Height);

/// <summary>
/// Local offline OCR using the bundled Tesseract engine, tessdata_best models, automatic image
/// preprocessing and multi-language recognition. Nothing is sent over the network.
/// </summary>
public static class OcrService
{
    private static readonly TimeSpan MaxRecognitionTime = TimeSpan.FromSeconds(24);

    private static readonly object AssetGate = new();
    // Asset path -> the verification epoch in which its hash was checked; each extraction bumps the
    // epoch so a model or native DLL swapped on disk after the first run is re-verified before use.
    private static readonly Dictionary<string, long> VerifiedAssets = new(StringComparer.OrdinalIgnoreCase);
    private static long _assetEpoch;

    private static readonly Dictionary<string, string> ModelHashes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["fas"] = "99e420969b5ddd2cb135b416316a7ed417c59c4faf9e0d28941348f6448114df",
        ["eng"] = "8280aed0782fe27257a68ea10fe7ef324ca0f8d85bd2fd145d1c2b560bcb66ba",
        ["ara"] = "ab9d157d8e38ca00e7e39c7d5363a5239e053f5b0dbdb3167dde9d8124335896",
        ["rus"] = "b617eb6830ffabaaa795dd87ea7fd251adfe9cf0efe05eb9a2e8128b7728d6b6",
        ["deu"] = "8407331d6aa0229dc927685c01a7938fc5a641d1a9524f74838cdac599f0d06e",
        ["fra"] = "907743d98915c91a3906dfbf6e48b97598346698fe53aaa797e1a064ffcac913",
        ["spa"] = "e2c1ffdad8b30f26c45d4017a9183d3a7f9aa69e59918be4f88b126fac99ab2c",
        ["tur"] = "e0c3338dc17503dc7d335a507c9ae01b2b46cfd07561171e1e1ac55d85e8e438",
        ["chi_sim"] = "4fef2d1306c8e87616d4d3e4c6c67faf5d44be3342290cf8f2f0f6e3aa7e735b",
        [OcrLanguages.OsdModel] = "9cf5d576fcc47564f11265841e5ca839001e7e6f38ff7f7aacf46d15a96b00ff"
    };

    private static readonly (string Name, string Hash)[] NativeFiles =
    {
        ("tesseract50.dll", "de4d04ec75095374d98f5dd7a60d14d7e2e0f76589db693eccf7ae658be8cb2b"),
        ("leptonica-1.82.0.dll", "dfcb3e6ed0b16bc55bfdbcf53543cfe42a354b87c3e35bd3a95eebf005d73e76"),
        ("msvcp140.dll", "59d325227321d52b9a523ea401ce6787a5d59f78229a0ff3a6f124e5d3445685"),
        ("vcruntime140.dll", "eb1ee979bf02324712346e5bdbfc59c785388bc50d18cc2688aae4b0734915a0"),
        ("vcruntime140_1.dll", "a14b4a42a2c6df04d6d53a8340816023d953406f7f3d94996c7cab30c414ff63")
    };

    public static string OcrRoot => Path.Combine(AppPaths.DataDirectory, "ocr");
    public static string TessdataDirectory => Path.Combine(OcrRoot, "tessdata");
    public static string NativeRoot => Path.Combine(OcrRoot, "native");
    public static string NativeDirectory => Path.Combine(NativeRoot, "x64");

    public static async Task<OcrResult> RecognizeAsync(BitmapSource image, string languageCode, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> languages = OcrLanguageDetector.ParseSelection(languageCode);
        return await RecognizeAsync(image, languages, autoDetect: false, defaultLanguage: languages[0], cancellationToken)
            .ConfigureAwait(false);
    }

    public static async Task<OcrResult> RecognizeAsync(
        BitmapSource image,
        IReadOnlyList<string> languages,
        bool autoDetect,
        string defaultLanguage,
        CancellationToken cancellationToken = default,
        bool useWindowsOcr = true)
    {
        ArgumentNullException.ThrowIfNull(image);
        var total = Stopwatch.StartNew();
        Interlocked.Increment(ref _assetEpoch);
        // Variant preparation rasterizes and PNG-encodes full-size buffers; keep it off the UI thread.
        if (!image.IsFrozen && image.CanFreeze) image.Freeze();
        OcrResult result;
        try
        {
            result = await Task.Run(() =>
            {
                IReadOnlyList<OcrVariant> variants = OcrImage.PrepareVariants(image);
                return RecognizeVariants(variants, languages, autoDetect, defaultLanguage, cancellationToken);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
        {
            throw new OcrException(OcrError.Cancelled, "OCR was cancelled.", ex);
        }

        if (useWindowsOcr && WindowsOcrService.IsSupportedOnThisSystem)
        {
            if (cancellationToken.IsCancellationRequested)
                throw new OcrException(OcrError.Cancelled, "OCR was cancelled.");
            try
            {
                string[] used = result.LanguageCode.Split('+', StringSplitOptions.RemoveEmptyEntries);
                byte[] colorPng = OcrImage.PrepareColorPng(image, WindowsOcrService.MaxImageDimension);
                WindowsOcrCandidate? windows = await WindowsOcrService.TryRecognizeAsync(colorPng, used, cancellationToken, result.LanguageCode)
                    .ConfigureAwait(false);
                if (windows is not null)
                {
                    double tesseractScore = OcrCandidateScorer.Score(result.Text, result.LanguageCode, result.Confidence);
                    if (windows.Score > tesseractScore)
                    {
                        // Keep the requested language set so the window does not collapse a manual
                        // multi-language selection to the single Windows recognizer code.
                        return new OcrResult(NormalizeExternalText(windows.Text, result.LanguageCode), result.LanguageCode, total.Elapsed,
                            Math.Round(Math.Min(100, windows.Score), 1), "windows");
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw new OcrException(OcrError.Cancelled, "OCR was cancelled.");
            }
            catch
            {
                // Windows OCR is an optional second engine; keep the Tesseract result on any failure.
            }
        }

        return result with { Elapsed = total.Elapsed, Engine = "tesseract" };
    }

    private static string NormalizeExternalText(string text, string languageCode)
    {
        bool persian = languageCode.Contains("fa", StringComparison.OrdinalIgnoreCase) &&
                       !languageCode.Contains("ar", StringComparison.OrdinalIgnoreCase);
        var lines = new List<string>();
        foreach (string line in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed.Length > 0)
                lines.Add(OcrLanguageDetector.SeparateScriptRuns(persian ? OcrLanguageDetector.NormalizePersian(trimmed) : trimmed));
        }
        return string.Join(Environment.NewLine, lines);
    }

    public static async Task<OcrResult> RecognizePngAsync(byte[] pngBytes, string languageCode, CancellationToken cancellationToken = default)
    {
        return await Task.Run(() => RecognizePng(pngBytes, languageCode, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Single-image compatibility entry point (used by tests and older test modes).</summary>
    public static OcrResult RecognizePng(byte[] pngBytes, string languageCode, CancellationToken cancellationToken = default)
    {
        if (pngBytes is null || pngBytes.Length == 0)
            throw new OcrException(OcrError.InvalidImage, "Image is empty.");
        BitmapSource image = OcrImage.LoadFromPng(pngBytes);
        IReadOnlyList<OcrVariant> variants = OcrImage.PrepareVariants(image);
        IReadOnlyList<string> languages = OcrLanguageDetector.ParseSelection(languageCode);
        return RecognizeVariants(variants, languages, autoDetect: false, defaultLanguage: languages[0], cancellationToken);
    }

    private static OcrResult RecognizeVariants(
        IReadOnlyList<OcrVariant> variants,
        IReadOnlyList<string> languages,
        bool autoDetect,
        string defaultLanguage,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested) throw new OcrException(OcrError.Cancelled, "OCR was cancelled.");
        if (variants is null || variants.Count == 0)
            throw new OcrException(OcrError.InvalidImage, "No OCR image was prepared.");

        var stopwatch = Stopwatch.StartNew();
        string baseline = OcrLanguages.Normalize(defaultLanguage);
        List<string> requested = NormalizeSelection(languages, baseline);
        List<string> selected = requested;

        try
        {
            OcrScript probeFlags = OcrScript.None;
            if (autoDetect)
            {
                probeFlags = ProbeScripts(variants, baseline, stopwatch, cancellationToken);
                if (probeFlags == OcrScript.None) probeFlags = DetectScripts(variants, cancellationToken);
                selected = OcrLanguageDetector.SuggestFromScripts(probeFlags, baseline).ToList();
                OcrDebug.Log($"auto script={probeFlags} selected={string.Join("+", selected)}");
            }

            OcrAttempt best = RunBest(variants, selected, cancellationToken, stopwatch);
            if (autoDetect && !OcrLanguageDetector.LooksLikeGarbage(best.Text) && stopwatch.Elapsed < MaxRecognitionTime)
            {
                List<string> suggested = OcrLanguageDetector.Suggest(best.Text, baseline).ToList();
                // The probe is a floor: the text pass may add a language family, but a family the
                // probe saw is never dropped because one of the passes misread it. Only an
                // inconclusive probe lets the recognized text narrow the set.
                List<string> refined = probeFlags == OcrScript.None
                    ? suggested
                    : UnionLanguages(selected, suggested);
                if (refined.Count > 0 && !SameLanguages(refined, selected))
                {
                    OcrAttempt second = RunBest(variants, refined, cancellationToken, stopwatch);
                    // A narrower set may replace the first pass only when it still reads nearly all
                    // of the text the first pass read.
                    if (!OcrLanguageDetector.LooksLikeGarbage(second.Text) && second.Text.Trim().Length > 0 &&
                        MeaningfulCount(second.Text) >= MeaningfulCount(best.Text) * 0.9)
                    {
                        best = second;
                        selected = refined;
                    }
                }
            }

            OcrDebug.Log($"pass selected={string.Join("+", selected)} variant={best.VariantName} conf={best.Confidence:0} lines={best.Lines?.Count ?? 0} text={best.Text.Replace("\r", "").Replace("\n", " | ")}");
            if (!OcrLanguageDetector.LooksLikeGarbage(best.Text) && best.Lines is { Count: > 0 } && selected.Count > 0)
            {
                best = ApplyLineRouting(best, variants, selected, baseline, cancellationToken, stopwatch);
                OcrDebug.Log($"routed text={best.Text.Replace("\r", "").Replace("\n", " | ")}");
            }

            cancellationToken.ThrowIfCancellationRequested();
            string text = NormalizeText(best.Text, selected);
            // Report the languages actually present in the recognized text (a Latin page the probe
            // also fed to the Persian model is still an English page), falling back to the models
            // that were used when there is no usable text.
            List<string> reported = selected;
            if (!OcrLanguageDetector.LooksLikeGarbage(text) && text.Trim().Length > 0)
            {
                List<string> fromText = OcrLanguageDetector.Suggest(text, baseline).ToList();
                if (fromText.Count > 0) reported = fromText;
            }
            return new OcrResult(text, OcrLanguageDetector.FormatCodes(reported), stopwatch.Elapsed, Math.Round(best.Confidence, 1));
        }
        catch (OcrException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw new OcrException(OcrError.Cancelled, "OCR was cancelled.");
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or TypeInitializationException)
        {
            throw new OcrException(OcrError.NativeUnavailable, "Tesseract native libraries could not be loaded.", ex);
        }
        catch (Exception ex)
        {
            throw new OcrException(OcrError.EngineFailed, "Tesseract could not recognize the image.", ex);
        }
    }

    private sealed record OcrWordBox(string Text, int X1, int Y1, int X2, int Y2, double Confidence);

    private sealed record OcrLineBox(string Text, int X1, int Y1, int X2, int Y2, double Confidence, IReadOnlyList<OcrWordBox>? Words = null);

    private sealed record OcrAttempt(string Text, double Confidence, double Score, string VariantName,
        IReadOnlyList<OcrLineBox>? Lines = null);

    private static OcrAttempt RunBest(
        IReadOnlyList<OcrVariant> variants,
        IReadOnlyList<string> languages,
        CancellationToken cancellationToken,
        Stopwatch stopwatch)
    {
        List<string> normalized = NormalizeSelection(languages, AppSettings.OcrDefaultLanguage);
        var models = new List<string>();
        foreach (string code in normalized)
        {
            if (OcrLanguages.TryGetModel(code, out string model) && !models.Contains(model))
                models.Add(model);
        }
        if (models.Count == 0)
            throw new OcrException(OcrError.UnsupportedLanguage, "No supported OCR language was selected.");

        EnsureAssets(models, includeOsd: false);
        cancellationToken.ThrowIfCancellationRequested();
        PrepareNativePath();

        string engineLanguage = string.Join("+", models);
        using var engine = new TesseractEngine(TessdataDirectory, engineLanguage, EngineMode.LstmOnly);
        engine.SetVariable("preserve_interword_spaces", "1");

        OcrAttempt best = new(string.Empty, 0, double.MinValue, variants[0].Name);
        OcrAttempt? bestAuto = null;
        OcrAttempt? bestSparse = null;
        // Debug-only: force one page segmentation mode for QA experiments.
        string? forcedMode = Environment.GetEnvironmentVariable("TYPEFIXER_OCR_PSM");
        if (!string.IsNullOrEmpty(forcedMode))
        {
            PageSegMode forced = forcedMode.ToLowerInvariant() switch
            {
                "sparse" or "11" => PageSegMode.SparseText,
                "block" or "6" => PageSegMode.SingleBlock,
                "line" => PageSegMode.SingleLine,
                _ => PageSegMode.Auto
            };
            foreach (OcrVariant variant in variants)
            {
                if (stopwatch.Elapsed > MaxRecognitionTime && best.Text.Length > 0) break;
                OcrAttempt attempt = RunPass(engine, variant, forced);
                OcrDebug.Log($"attempt variant={variant.Name} mode={forcedMode} conf={attempt.Confidence:0} score={attempt.Score:0.0} chars={attempt.Text.Length} lines={attempt.Lines?.Count ?? 0}");
                if (attempt.Score > best.Score) best = attempt;
            }
            return best;
        }
        // Always run every prepared variant once with automatic layout analysis.
        foreach (OcrVariant variant in variants)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (stopwatch.Elapsed > MaxRecognitionTime && best.Text.Length > 0) break;
            OcrAttempt attempt = RunPass(engine, variant, PageSegMode.Auto);
            OcrDebug.Log($"attempt variant={variant.Name} mode=auto conf={attempt.Confidence:0} score={attempt.Score:0.0} chars={attempt.Text.Length} lines={attempt.Lines?.Count ?? 0}");
            if (attempt.Score > best.Score) best = attempt;
            if (bestAuto is null || attempt.Score > bestAuto.Score) bestAuto = attempt;
        }

        // SparseText reads cell- and label-like layouts better than page segmentation. Run it on
        // every variant (the extra variants exist exactly for hard layouts) and keep the best read.
        if (stopwatch.Elapsed < MaxRecognitionTime)
        {
            OcrVariant bestVariant = variants.FirstOrDefault(v => v.Name == best.VariantName) ?? variants[0];
            OcrAttempt sparse = RunPass(engine, bestVariant, PageSegMode.SparseText);
            OcrDebug.Log($"attempt variant={bestVariant.Name} mode=sparse conf={sparse.Confidence:0} score={sparse.Score:0.0} chars={sparse.Text.Length} lines={sparse.Lines?.Count ?? 0}");
            if (sparse.Score > best.Score) best = sparse;
            if (bestSparse is null || sparse.Score > bestSparse.Score) bestSparse = sparse;
        }
        foreach (OcrVariant variant in variants)
        {
            if (variant.Name == best.VariantName || stopwatch.Elapsed >= MaxRecognitionTime) continue;
            cancellationToken.ThrowIfCancellationRequested();
            OcrAttempt sparse = RunPass(engine, variant, PageSegMode.SparseText);
            OcrDebug.Log($"attempt variant={variant.Name} mode=sparse conf={sparse.Confidence:0} score={sparse.Score:0.0} chars={sparse.Text.Length} lines={sparse.Lines?.Count ?? 0}");
            if (sparse.Score > best.Score) best = sparse;
            if (bestSparse is null || sparse.Score > bestSparse.Score) bestSparse = sparse;
        }

        // A sidebar or navigation column can be dropped entirely by Tesseract's automatic layout
        // analysis. When SparseText reads clearly more real text (>=25%) with comparable confidence
        // and no garbage, prefer it even if its weak-line penalty makes its score slightly lower.
        if (bestAuto is not null && bestSparse is not null && !ReferenceEquals(best, bestSparse) &&
            !OcrLanguageDetector.LooksLikeGarbage(bestSparse.Text) && !OcrLanguageDetector.LooksLikeGarbage(bestAuto.Text) &&
            bestSparse.Confidence >= Math.Max(60, bestAuto.Confidence - 20) &&
            bestSparse.Score >= bestAuto.Score - 20 &&
            MeaningfulCount(bestSparse.Text) >= MeaningfulCount(bestAuto.Text) * 1.25)
        {
            best = bestSparse;
        }

        // A dense single block is a useful last resort for tightly cropped text.
        if (OcrLanguageDetector.LooksLikeGarbage(best.Text) && stopwatch.Elapsed < MaxRecognitionTime)
        {
            OcrAttempt attempt = RunPass(engine, variants[0], PageSegMode.SingleBlock);
            if (attempt.Score > best.Score) best = attempt;
        }
        return best;
    }

    private static OcrAttempt RunPass(TesseractEngine engine, OcrVariant variant, PageSegMode mode)
    {
        using Pix pix = Pix.LoadFromMemory(variant.Png);
        using Tesseract.Page page = engine.Process(pix, mode);
        string text = page.GetText() ?? string.Empty;
        double confidence = page.GetMeanConfidence() * 100.0;
        var lines = new List<OcrLineBox>();
        var words = new List<OcrWordBox>();
        try
        {
            using ResultIterator iterator = page.GetIterator();
            iterator.Begin();
            do
            {
                string lineText = (iterator.GetText(PageIteratorLevel.TextLine) ?? string.Empty).Trim();
                if (lineText.Length == 0) continue;
                if (!iterator.TryGetBoundingBox(PageIteratorLevel.TextLine, out Tesseract.Rect box)) continue;
                double lineConfidence = iterator.GetConfidence(PageIteratorLevel.TextLine);
                lines.Add(new OcrLineBox(lineText, box.X1, box.Y1, box.X2, box.Y2, lineConfidence));
            } while (iterator.Next(PageIteratorLevel.TextLine));
        }
        catch
        {
            lines.Clear();
        }
        if (lines.Count > 0)
        {
            try
            {
                using ResultIterator wordIterator = page.GetIterator();
                wordIterator.Begin();
                do
                {
                    string wordText = (wordIterator.GetText(PageIteratorLevel.Word) ?? string.Empty).Trim();
                    if (wordText.Length == 0) continue;
                    if (!wordIterator.TryGetBoundingBox(PageIteratorLevel.Word, out Tesseract.Rect wb)) continue;
                    double wordConfidence = wordIterator.GetConfidence(PageIteratorLevel.Word);
                    words.Add(new OcrWordBox(wordText, wb.X1, wb.Y1, wb.X2, wb.Y2, wordConfidence));
                } while (wordIterator.Next(PageIteratorLevel.Word));
            }
            catch
            {
                words.Clear();
            }
        }
        if (words.Count > 0)
        {
            var grouped = new List<OcrWordBox>?[lines.Count];
            foreach (OcrWordBox word in words)
            {
                double wy = (word.Y1 + word.Y2) / 2.0;
                double wx = (word.X1 + word.X2) / 2.0;
                int bestLine = 0;
                double bestDistance = double.MaxValue;
                for (int i = 0; i < lines.Count; i++)
                {
                    OcrLineBox line = lines[i];
                    double dy = wy < line.Y1 ? line.Y1 - wy : wy > line.Y2 ? wy - line.Y2 : 0;
                    // Horizontal distance keeps words of a neighbouring column out of this line.
                    double dx = wx < line.X1 ? line.X1 - wx : wx > line.X2 ? wx - line.X2 : 0;
                    double distance = dy + dx + Math.Abs(wy - (line.Y1 + line.Y2) / 2.0) * 0.01;
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        bestLine = i;
                    }
                }
                (grouped[bestLine] ??= new List<OcrWordBox>()).Add(word);
            }
            for (int i = 0; i < lines.Count; i++)
            {
                if (grouped[i] is { Count: > 0 } list) lines[i] = lines[i] with { Words = list };
            }
        }
        int weakLines = 0;
        foreach (OcrLineBox line in lines)
            if (line.Confidence < 50 && line.Text.Any(char.IsLetterOrDigit)) weakLines++;
        double attemptScore = OcrCandidateScorer.AttemptScore(text, confidence, weakLines);
        OcrDebug.Log($"runpass variant={variant.Name} mode={mode} conf={confidence:0} score={attemptScore:0.0} weak={weakLines} lines={lines.Count} raw={text.Replace("\r", "").Replace("\n", " | ")}");
        return new OcrAttempt(text, confidence, attemptScore, variant.Name, lines);
    }

    /// <summary>
    /// Rebuilds the page text in visual reading order (columns, tables, label/value rows), re-reads
    /// mixed-script lines run by run and retries single-language lines with the matching model.
    /// </summary>
    private static OcrAttempt ApplyLineRouting(
        OcrAttempt best,
        IReadOnlyList<OcrVariant> variants,
        IReadOnlyList<string> selected,
        string baseline,
        CancellationToken cancellationToken,
        Stopwatch stopwatch)
    {
        if (best.Lines is null || best.Lines.Count == 0) return best;
        OcrVariant variant = variants.FirstOrDefault(v => v.Name == best.VariantName) ?? variants[0];
        List<OcrLineBox> segments = SplitSegments(best.Lines);
        bool rtl = IsRtlBase(best.Text, selected);
        var remaining = new List<OcrLineBox>(segments);
        var ordered = new List<OcrLineBox>(segments.Count);
        foreach (OcrTextSegment segment in OcrReadingOrder.Order(
                     segments.Select(s => new OcrTextSegment(s.Text, s.X1, s.Y1, s.X2, s.Y2)).ToList(), rtl))
        {
            int match = remaining.FindIndex(s => s.Text == segment.Text && s.X1 == segment.X1 && s.Y1 == segment.Y1 && s.X2 == segment.X2 && s.Y2 == segment.Y2);
            if (match < 0) match = 0;
            ordered.Add(remaining[match]);
            remaining.RemoveAt(match);
        }
        foreach (OcrLineBox logLine in ordered)
            OcrDebug.Log($"seg ({logLine.X1},{logLine.Y1})-({logLine.X2},{logLine.Y2}) conf={logLine.Confidence:0} words={logLine.Words?.Count ?? 0} text={logLine.Text} [{string.Join("|", logLine.Words?.Select(w => w.Text) ?? Enumerable.Empty<string>())}]");
        var engines = new Dictionary<string, TesseractEngine>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var output = new List<string>(ordered.Count);
            int processed = 0;
            double previousBottom = 0;
            double previousHeight = 0;
            void AddLine(OcrLineBox line, string text)
            {
                double height = Math.Max(1, line.Y2 - line.Y1);
                if (output.Count > 0)
                {
                    double gap = line.Y1 - previousBottom;
                    if (gap > Math.Max(8, Math.Min(height, previousHeight) * 0.8)) output.Add(string.Empty);
                }
                output.Add(text);
                previousBottom = line.Y2;
                previousHeight = height;
            }
            foreach (OcrLineBox line in ordered)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (stopwatch.Elapsed >= MaxRecognitionTime || processed >= 80)
                {
                    AddLine(line, line.Text);
                    continue;
                }
                processed++;
                if (line.Words is { Count: >= 2 } && IsMixedScriptLine(line.Text))
                {
                    string routed = RerouteMixedLine(variant, line, selected, engines, cancellationToken, stopwatch);
                    if (!string.IsNullOrWhiteSpace(routed) && !string.Equals(routed, line.Text, StringComparison.Ordinal))
                    {
                        AddLine(line, routed.Replace("\r", " ").Replace("\n", " ").Trim());
                        continue;
                    }
                }
                // Single-script lines still carry digit tokens that the Arabic model read as
                // Persian digits or lookalikes (e.g. a shortcut chip); retry those with the Latin model.
                string lineText = line.Text;
                if (lineText.Any(char.IsDigit) && stopwatch.Elapsed < MaxRecognitionTime)
                    lineText = FixDigitTokens(variant, line, lineText, selected, engines, cancellationToken, stopwatch);
                List<string> lineLanguages = OcrLanguageDetector.Suggest(lineText, baseline)
                    .Where(code => selected.Contains(code, StringComparer.OrdinalIgnoreCase))
                    .ToList();
                if (lineLanguages.Count == 0 || SameLanguages(lineLanguages, selected))
                {
                    AddLine(line, lineText);
                    continue;
                }
                string candidateLanguage = OcrLanguageDetector.FormatCodes(lineLanguages);
                string newText = RecognizeLine(variant, line, lineLanguages, engines);
                if (string.IsNullOrWhiteSpace(newText) || OcrLanguageDetector.LooksLikeGarbage(newText))
                {
                    AddLine(line, lineText);
                    continue;
                }
                double oldScore = OcrCandidateScorer.Score(lineText, selected.Count == 1 ? selected[0] : string.Join("+", selected), line.Confidence);
                double newScore = OcrCandidateScorer.Score(newText, candidateLanguage, line.Confidence);
                // A narrower model may fix letters but must not lose the numbers the line already had.
                bool keepsDigits = DigitCount(lineText) == 0 || DigitCount(newText) >= DigitCount(lineText);
                // Keep the baseline unless the line-specific model is clearly at least as good;
                // the old margin (1.5) rejected lines where the single-language model recovered digits.
                AddLine(line, keepsDigits && newScore > oldScore + 0.25 ? newText.Replace("\r", " ").Replace("\n", " ").Trim() : lineText);
            }
            return best with { Text = string.Join(Environment.NewLine, output) };
        }
        finally
        {
            foreach (TesseractEngine engine in engines.Values)
            {
                try { engine.Dispose(); } catch { }
            }
        }
    }

    /// <summary>
    /// A Tesseract text line can span several columns when the layout analysis merges them; split
    /// such a line wherever the gap between neighbouring words is much larger than a line height.
    /// </summary>
    private static List<OcrLineBox> SplitSegments(IReadOnlyList<OcrLineBox> lines)
    {
        var result = new List<OcrLineBox>(lines.Count);
        foreach (OcrLineBox line in lines)
        {
            if (line.Words is not { Count: >= 2 } words)
            {
                result.Add(line);
                continue;
            }
            double height = Math.Max(1, line.Y2 - line.Y1);
            List<OcrWordBox> sorted = words.OrderBy(w => w.X1).ToList();
            var groups = new List<List<OcrWordBox>>();
            int start = 0;
            for (int i = 1; i <= sorted.Count; i++)
            {
                if (i == sorted.Count || sorted[i].X1 - sorted[i - 1].X2 > height * 1.6)
                {
                    groups.Add(sorted.GetRange(start, i - start));
                    start = i;
                }
            }
            if (groups.Count <= 1)
            {
                // Tesseract's SparseText drops the spaces between Persian words ("نامگزارش"); rebuilding
                // an RTL line from its word boxes restores them. Latin lines keep the engine text so
                // URLs and multi-word Latin phrases are not reordered.
                result.Add(line.Words is { Count: >= 2 } singleWords && IsRtlBase(line.Text, Array.Empty<string>())
                    ? BuildSegment(singleWords, line)
                    : line);
                continue;
            }
            foreach (List<OcrWordBox> group in groups)
                result.Add(BuildSegment(group, line));
        }
        // Tesseract can emit the same area twice with slightly different boxes; keep the more
        // confident segment when two boxes overlap by most of the smaller one.
        var filtered = new List<OcrLineBox>(result.Count);
        foreach (OcrLineBox candidate in result)
        {
            int clash = filtered.FindIndex(existing => BoxOverlapRatio(existing, candidate) >= 0.6);
            if (clash < 0)
            {
                filtered.Add(candidate);
                continue;
            }
            if (candidate.Confidence > filtered[clash].Confidence) filtered[clash] = candidate;
        }
        return filtered;
    }

    private static double BoxOverlapRatio(OcrLineBox a, OcrLineBox b)
    {
        int x1 = Math.Max(a.X1, b.X1), y1 = Math.Max(a.Y1, b.Y1), x2 = Math.Min(a.X2, b.X2), y2 = Math.Min(a.Y2, b.Y2);
        if (x2 <= x1 || y2 <= y1) return 0;
        double intersection = (double)(x2 - x1) * (y2 - y1);
        double areaA = (double)Math.Max(1, a.X2 - a.X1) * Math.Max(1, a.Y2 - a.Y1);
        double areaB = (double)Math.Max(1, b.X2 - b.X1) * Math.Max(1, b.Y2 - b.Y1);
        return intersection / Math.Min(areaA, areaB);
    }

    private static OcrLineBox BuildSegment(IReadOnlyList<OcrWordBox> words, OcrLineBox line)
    {
        int x1 = words.Min(w => w.X1), y1 = words.Min(w => w.Y1), x2 = words.Max(w => w.X2), y2 = words.Max(w => w.Y2);
        bool rtl = IsRtlBase(string.Join(" ", words.Select(w => w.Text)), Array.Empty<string>());
        IEnumerable<OcrWordBox> ordered = rtl
            ? words.OrderByDescending(w => (w.X1 + w.X2) / 2.0)
            : words.OrderBy(w => (w.X1 + w.X2) / 2.0);
        string text = string.Join(" ", ordered.Select(w => w.Text));
        double confidence = words.Average(w => w.Confidence);
        return new OcrLineBox(text, x1, y1, x2, y2, confidence, words);
    }

    private static bool IsRtlBase(string? text, IReadOnlyList<string> selected)
    {
        int arabic = 0, latin = 0;
        foreach (char c in text ?? string.Empty)
        {
            if (OcrLanguageDetector.IsArabicLetter(c)) arabic++;
            else if (OcrLanguageDetector.IsLatinLetter(c)) latin++;
        }
        if (arabic != latin) return arabic > latin;
        return selected.Count > 0 && selected[0] is "fa" or "ar";
    }

    private static List<string> UnionLanguages(IReadOnlyList<string> first, IReadOnlyList<string> second)
    {
        var result = new List<string>(first);
        foreach (string code in second)
        {
            string normalized = OcrLanguages.Normalize(code);
            if (!result.Contains(normalized)) result.Add(normalized);
        }
        return result;
    }

    private static int MeaningfulCount(string? text)
    {
        int count = 0;
        foreach (char c in text ?? string.Empty) if (char.IsLetterOrDigit(c)) count++;
        return count;
    }

    private static string RecognizeLine(
        OcrVariant variant,
        OcrLineBox line,
        IReadOnlyList<string> languages,
        Dictionary<string, TesseractEngine> engines)
    {
        var models = new List<string>();
        foreach (string code in languages)
        {
            if (OcrLanguages.TryGetModel(code, out string model) && !models.Contains(model)) models.Add(model);
        }
        if (models.Count == 0) return string.Empty;
        EnsureAssets(models, includeOsd: false);
        string engineLanguage = string.Join("+", models);
        if (!engines.TryGetValue(engineLanguage, out TesseractEngine? engine))
        {
            PrepareNativePath();
            engine = new TesseractEngine(TessdataDirectory, engineLanguage, EngineMode.LstmOnly);
            engine.SetVariable("preserve_interword_spaces", "1");
            engines[engineLanguage] = engine;
        }
        byte[] crop = OcrImage.CropPng(variant.Png, line.X1, line.Y1, line.X2, line.Y2, 6);
        using Pix pix = Pix.LoadFromMemory(crop);
        using Tesseract.Page page = engine.Process(pix, PageSegMode.SingleLine);
        return NormalizeText(page.GetText() ?? string.Empty).Trim();
    }

    internal static class OcrDebug
    {
        // Diagnostics write recognized text and processed images to disk, so they are compiled in only
        // for Debug builds (environment variables inherited from a launcher must not expose user content).
#if DEBUG
        private static readonly string? FilePath = Environment.GetEnvironmentVariable("TYPEFIXER_OCR_DEBUG");
#else
        private static readonly string? FilePath = null;
#endif

        public static void Log(string message)
        {
            if (string.IsNullOrEmpty(FilePath)) return;
            try { System.IO.File.AppendAllText(FilePath, message + Environment.NewLine); } catch { }
        }

        /// <summary>Debug-only: when TYPEFIXER_OCR_DUMP names a folder, prepared variants are saved there.</summary>
        public static void Dump(string name, byte[] png)
        {
#if DEBUG
            string? directory = Environment.GetEnvironmentVariable("TYPEFIXER_OCR_DUMP");
            if (string.IsNullOrEmpty(directory)) return;
            try
            {
                System.IO.Directory.CreateDirectory(directory);
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(directory, name + ".png"), png);
            }
            catch { }
#endif
        }
    }

    private static bool IsMixedScriptLine(string? text)
    {
        OcrScript scripts = OcrLanguageDetector.DetectScripts(text);
        return (scripts & OcrScript.Arabic) != 0 && (scripts & OcrScript.Latin) != 0;
    }

    /// <summary>Dominant script of a token, counted on letters only so digits stay neutral.</summary>
    private static OcrScript ScriptOf(string? text)
    {
        int arabic = 0, latin = 0, cyrillic = 0, han = 0;
        foreach (char c in text ?? string.Empty)
        {
            if (OcrLanguageDetector.IsArabicLetter(c)) arabic++;
            else if (OcrLanguageDetector.IsLatinLetter(c)) latin++;
            else if (c is (>= '\u0400' and <= '\u052F')) cyrillic++;
            else if (c is (>= '\u4E00' and <= '\u9FFF') or (>= '\u3400' and <= '\u4DBF') or (>= '\uF900' and <= '\uFAFF')) han++;
        }
        if (arabic == 0 && latin == 0)
        {
            if (cyrillic > 0) return OcrScript.Cyrillic;
            return han > 0 ? OcrScript.Han : OcrScript.None;
        }
        return arabic >= latin ? OcrScript.Arabic : OcrScript.Latin;
    }

    /// <summary>
    /// Re-reads each same-script run of a mixed Arabic/Latin line with the single-language model
    /// (one crop per run instead of tiny per-word crops). Short runs are also tried with the other
    /// script model, digit runs are re-read with the Latin model, and the line is reassembled in the
    /// reading order of the majority script.
    /// </summary>
    private static string RerouteMixedLine(
        OcrVariant variant,
        OcrLineBox line,
        IReadOnlyList<string> selected,
        Dictionary<string, TesseractEngine> engines,
        CancellationToken cancellationToken,
        Stopwatch stopwatch)
    {
        List<OcrWordBox> words = line.Words!.OrderBy(w => (w.X1 + w.X2) / 2.0).ToList();
        string arabicLanguage = selected.FirstOrDefault(c => c is "fa" or "ar") ?? "fa";
        string latinLanguage = selected.FirstOrDefault(c => c is "en" or "de" or "fr" or "es" or "tr") ?? "en";
        int lineArabic = CountLetters(line.Text, arabic: true);
        int lineLatin = CountLetters(line.Text, arabic: false);
        bool lineRtl = lineArabic >= lineLatin;
        var items = new List<(string Text, double CenterX, OcrScript Script)>();
        int index = 0;
        int runs = 0;
        bool CanRead() => stopwatch.Elapsed < MaxRecognitionTime && runs < 14;
        while (index < words.Count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            OcrWordBox first = words[index];
            OcrScript script = ScriptOf(first.Text);
            int end = index + 1;
            while (end < words.Count && ScriptOf(words[end].Text) == script) end++;
            List<OcrWordBox> run = words.GetRange(index, end - index);
            int x1 = run.Min(w => w.X1), x2 = run.Max(w => w.X2);
            double centerX = (x1 + x2) / 2.0;
            if (script == OcrScript.None)
            {
                // Digits and punctuation: keep the left-to-right order and retry with the Latin
                // model so numbers stay canonical and split digit groups regain their spaces.
                string original = string.Join(" ", run.Select(w => w.Text));
                string bestDigits = original;
                if (run.Any(w => w.Text.Any(char.IsDigit)) && CanRead())
                {
                    runs++;
                    (string Text, double Confidence) candidate = RecognizeRunCrop(variant, line, x1, x2, latinLanguage, engines);
                    if (AcceptDigitRun(original, candidate.Text) && !OcrLanguageDetector.LooksLikeGarbage(candidate.Text))
                        bestDigits = candidate.Text.Replace("\r", " ").Replace("\n", " ").Trim();
                    OcrDebug.Log($"mixed digits orig={original} cand={candidate.Text} -> {bestDigits}");
                }
                items.Add((bestDigits, centerX, ScriptOf(bestDigits)));
                index = end;
                continue;
            }
            IEnumerable<OcrWordBox> visual = script == OcrScript.Arabic
                ? run.OrderByDescending(w => (w.X1 + w.X2) / 2.0)
                : run.OrderBy(w => (w.X1 + w.X2) / 2.0);
            string ownText = string.Join(" ", visual.Select(w => w.Text));
            string ownLanguage = script == OcrScript.Arabic ? arabicLanguage : latinLanguage;
            string bestText = ownText;
            OcrScript bestScript = script;
            // Small line crops give unreliable engine confidence, so runs are compared on text
            // quality alone (digits, words, script agreement).
            double bestScore = OcrCandidateScorer.Score(ownText, ownLanguage, 0);
            if (CanRead())
            {
                runs++;
                (string Text, double Confidence) own = RecognizeRunCrop(variant, line, x1, x2, ownLanguage, engines);
                if (!string.IsNullOrWhiteSpace(own.Text) && !OcrLanguageDetector.LooksLikeGarbage(own.Text))
                {
                    OcrScript ownReadScript = ScriptOf(own.Text);
                    if (ownReadScript == script || ownReadScript == OcrScript.None)
                    {
                        double score = OcrCandidateScorer.Score(own.Text, ownLanguage, 0);
                        OcrDebug.Log($"mixed run box=({x1},{line.Y1},{x2},{line.Y2}) {ownLanguage} conf={own.Confidence:0} orig={ownText} -> {own.Text} score={score:0.0}");
                        if (score > bestScore + 0.25)
                        {
                            bestScore = score;
                            bestText = own.Text.Replace("\r", " ").Replace("\n", " ").Trim();
                        }
                    }
                }
                // Short runs in the wrong model's script are the usual combined-model artifacts
                // (a Persian word read as "olin"); try the other script model and prefer its reading
                // on a tie because the run sits inside the other script's line.
                int letters = run.Sum(w => w.Text.Count(char.IsLetter));
                bool suspect = script == OcrScript.Latin
                    ? (lineRtl && letters <= 6)
                    : (!lineRtl && letters <= 8);
                if (suspect && stopwatch.Elapsed < MaxRecognitionTime && runs < 15)
                {
                    runs++;
                    string otherLanguage = script == OcrScript.Arabic ? latinLanguage : arabicLanguage;
                    OcrScript wanted = script == OcrScript.Arabic ? OcrScript.Latin : OcrScript.Arabic;
                    (string Text, double Confidence) other = RecognizeRunCrop(variant, line, x1, x2, otherLanguage, engines);
                    if (!string.IsNullOrWhiteSpace(other.Text) && !OcrLanguageDetector.LooksLikeGarbage(other.Text) &&
                        ScriptOf(other.Text) == wanted)
                    {
                        double score = OcrCandidateScorer.Score(other.Text, otherLanguage, 0);
                        OcrDebug.Log($"mixed cross box=({x1},{line.Y1},{x2},{line.Y2}) {otherLanguage} conf={other.Confidence:0} orig={ownText} -> {other.Text} score={score:0.0} best={bestScore:0.0}");
                        if (score >= bestScore)
                        {
                            bestScore = score;
                            bestText = other.Text.Replace("\r", " ").Replace("\n", " ").Trim();
                            bestScript = wanted;
                        }
                    }
                }
            }
            items.Add((bestText, centerX, bestScript));
            index = end;
        }
        if (items.Count == 0) return line.Text;
        int arabicWords = items.Count(i => i.Script == OcrScript.Arabic);
        int latinWords = items.Count(i => i.Script == OcrScript.Latin);
        bool rtlBase = arabicWords != latinWords
            ? arabicWords > latinWords
            : (selected.FirstOrDefault() ?? "fa") is "fa" or "ar";
        return AssembleMixedLine(items, rtlBase);
    }

    private static int CountLetters(string? text, bool arabic)
    {
        int count = 0;
        foreach (char c in text ?? string.Empty)
        {
            if (arabic ? OcrLanguageDetector.IsArabicLetter(c) : OcrLanguageDetector.IsLatinLetter(c)) count++;
        }
        return count;
    }

    /// <summary>
    /// Re-reads pure digit/punctuation tokens of a single-script line with the Latin model and
    /// keeps the reading only when it is a clear improvement (see <see cref="AcceptDigitRun"/>).
    /// </summary>
    private static string FixDigitTokens(
        OcrVariant variant,
        OcrLineBox line,
        string text,
        IReadOnlyList<string> selected,
        Dictionary<string, TesseractEngine> engines,
        CancellationToken cancellationToken,
        Stopwatch stopwatch)
    {
        if (line.Words is not { Count: >= 1 }) return text;
        string? latinLanguage = selected.FirstOrDefault(c => c is "en" or "de" or "fr" or "es" or "tr");
        if (latinLanguage is null) return text;
        string[] tokens = text.Split(' ');
        var consumed = new bool[tokens.Length];
        foreach (OcrWordBox word in line.Words.OrderBy(w => w.X1))
        {
            if (stopwatch.Elapsed >= MaxRecognitionTime) break;
            cancellationToken.ThrowIfCancellationRequested();
            if (!word.Text.Any(char.IsDigit) || word.Text.Any(char.IsLetter)) continue;
            // Replace exactly one whole token equal to this word, never every substring match.
            int tokenIndex = -1;
            for (int i = 0; i < tokens.Length; i++)
            {
                if (!consumed[i] && string.Equals(tokens[i], word.Text, StringComparison.Ordinal)) { tokenIndex = i; break; }
            }
            if (tokenIndex < 0) continue;
            consumed[tokenIndex] = true;
            (string Text, double Confidence) candidate = RecognizeRunCrop(variant, line, word.X1, word.X2, latinLanguage, engines);
            string clean = candidate.Text.Replace("\r", " ").Replace("\n", " ").Trim();
            OcrDebug.Log($"digits token ({word.X1},{word.Y1}) {word.Text} -> {clean}");
            if (string.IsNullOrWhiteSpace(clean) || clean == word.Text || clean.Contains(' ') ||
                OcrLanguageDetector.LooksLikeGarbage(clean)) continue;
            if (!AcceptDigitRun(word.Text, clean)) continue;
            tokens[tokenIndex] = clean;
        }
        return string.Join(" ", tokens);
    }

    private static bool AcceptDigitRun(string original, string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return false;
        bool newLetters = candidate.Any(OcrLanguageDetector.IsLatinLetter);
        bool oldLetters = original.Any(char.IsLetter);
        // Letters replacing a lone digit are fine (a word read as a single digit), and so is a code
        // like Ctrl+Alt+T that the Arabic model turned into digits; a plain digit group must never
        // turn into plain letters: the Latin model misreads Persian digits that way.
        if (newLetters)
            return (!oldLetters && original.Trim().Length <= 2) ||
                   candidate.Any(c => char.IsDigit(c) || c is '+' or '-' or '.' or ':' or '_' or '/' or '@');
        int oldDigits = DigitCount(original), newDigits = DigitCount(candidate);
        if (newDigits < oldDigits) return false;
        if (newDigits > oldDigits) return true;
        return newDigits > 0 && HasArabicDigit(original) && !HasArabicDigit(candidate);
    }

    private static int DigitCount(string? text)
    {
        int count = 0;
        foreach (char c in text ?? string.Empty) if (char.IsDigit(c)) count++;
        return count;
    }

    private static bool HasArabicDigit(string? text)
    {
        foreach (char c in text ?? string.Empty)
            if (c is (>= '\u0660' and <= '\u0669') or (>= '\u06F0' and <= '\u06F9')) return true;
        return false;
    }

    private static string AssembleMixedLine(IReadOnlyList<(string Text, double CenterX, OcrScript Script)> visual, bool rtlBase)
    {
        if (!rtlBase)
            return string.Join(" ", visual.Select(i => i.Text).Where(t => t.Length > 0));
        // RTL base: Arabic words are separate right-to-left clusters; runs of Latin words keep their
        // internal left-to-right order; neutral tokens (digits, punctuation) join a neighbour.
        var clusters = new List<(bool Rtl, List<string> Items)>();
        int i = 0;
        while (i < visual.Count)
        {
            var item = visual[i];
            if (item.Script == OcrScript.Latin)
            {
                var cluster = new List<string>();
                while (i < visual.Count && visual[i].Script == OcrScript.Latin)
                {
                    cluster.Add(visual[i].Text);
                    i++;
                }
                clusters.Add((false, cluster));
            }
            else if (item.Script == OcrScript.Arabic)
            {
                clusters.Add((true, new List<string> { item.Text }));
                i++;
            }
            else
            {
                bool leftLatin = i > 0 && visual[i - 1].Script == OcrScript.Latin;
                bool rightLatin = i + 1 < visual.Count && visual[i + 1].Script == OcrScript.Latin;
                bool rightArabic = i + 1 < visual.Count && visual[i + 1].Script == OcrScript.Arabic;
                if (leftLatin && clusters.Count > 0 && !clusters[^1].Rtl)
                {
                    clusters[^1].Items.Add(item.Text);
                }
                else if (rightLatin)
                {
                    int j = i + 1;
                    var cluster = new List<string> { item.Text };
                    while (j < visual.Count && visual[j].Script == OcrScript.Latin)
                    {
                        cluster.Add(visual[j].Text);
                        j++;
                    }
                    clusters.Add((false, cluster));
                    i = j - 1;
                }
                else if (rightArabic)
                {
                    // Visually left of an Arabic word: logically it follows that word.
                    clusters.Add((true, new List<string> { visual[i + 1].Text, item.Text }));
                    i++;
                }
                else if (clusters.Count > 0 && clusters[^1].Rtl)
                {
                    clusters[^1].Items.Insert(0, item.Text);
                }
                else
                {
                    clusters.Add((true, new List<string> { item.Text }));
                }
                i++;
            }
        }
        var result = new List<string>();
        for (int k = clusters.Count - 1; k >= 0; k--)
            result.Add(string.Join(" ", clusters[k].Items.Where(t => t.Length > 0)));
        return string.Join(" ", result.Where(s => s.Length > 0));
    }

    private static (string Text, double Confidence) RecognizeRunCrop(
        OcrVariant variant,
        OcrLineBox line,
        int x1,
        int x2,
        string language,
        Dictionary<string, TesseractEngine> engines)
    {
        int height = Math.Max(1, line.Y2 - line.Y1);
        int padY = Math.Max(3, (int)Math.Round(height * 0.25));
        (string Text, double Confidence) result = RecognizeCrop(variant, x1 - 2, line.Y1 - padY, x2 + 2, line.Y2 + padY,
            new[] { language }, engines, PageSegMode.SingleLine);
        if (string.IsNullOrWhiteSpace(result.Text) || OcrLanguageDetector.LooksLikeGarbage(result.Text))
            result = RecognizeCrop(variant, x1 - 2, line.Y1 - padY, x2 + 2, line.Y2 + padY,
                new[] { language }, engines, PageSegMode.SingleWord);
        return result;
    }

    private static (string Text, double Confidence) RecognizeCrop(
        OcrVariant variant,
        int x1, int y1, int x2, int y2,
        IReadOnlyList<string> languages,
        Dictionary<string, TesseractEngine> engines,
        PageSegMode mode)
    {
        var models = new List<string>();
        foreach (string code in languages)
        {
            if (OcrLanguages.TryGetModel(code, out string model) && !models.Contains(model)) models.Add(model);
        }
        if (models.Count == 0) return (string.Empty, 0);
        EnsureAssets(models, includeOsd: false);
        string engineLanguage = string.Join("+", models);
        if (!engines.TryGetValue(engineLanguage, out TesseractEngine? engine))
        {
            PrepareNativePath();
            engine = new TesseractEngine(TessdataDirectory, engineLanguage, EngineMode.LstmOnly);
            engine.SetVariable("preserve_interword_spaces", "1");
            engines[engineLanguage] = engine;
        }
        byte[] crop = OcrImage.CropPng(variant.Png, x1, y1, x2, y2, 4);
        using Pix pix = Pix.LoadFromMemory(crop);
        using Tesseract.Page page = engine.Process(pix, mode);
        return (NormalizeText(page.GetText() ?? string.Empty).Trim(), page.GetMeanConfidence() * 100.0);
    }

    private static OcrScript DetectScripts(IReadOnlyList<OcrVariant> variants, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureAssets(new[] { OcrLanguages.OsdModel }, includeOsd: true);
            PrepareNativePath();
            using var engine = new TesseractEngine(TessdataDirectory, OcrLanguages.OsdModel, EngineMode.TesseractOnly);
            using Pix pix = Pix.LoadFromMemory(variants[0].Png);
            using Tesseract.Page page = engine.Process(pix, PageSegMode.OsdOnly);
            page.DetectBestOrientationAndScript(out _, out _, out string scriptName, out _);
            return OcrLanguageDetector.FromOsdScript(scriptName);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // OSD is advisory: when it is unavailable, auto mode falls back to the selected languages.
            return OcrScript.None;
        }
    }

    /// <summary>
    /// Cheap script probe used when OSD fails on a crop: recognizes a downscaled copy with the
    /// baseline model and with English, and keeps the family whose text scores best.
    /// </summary>
    private static OcrScript ProbeScripts(IReadOnlyList<OcrVariant> variants, string baseline, Stopwatch stopwatch, CancellationToken cancellationToken)
    {
        try
        {
            // Always probe every script family we ship, whatever the baseline is, so a Persian page
            // is still detected when the user's default language is English (and vice versa).
            var codes = new List<string>();
            if (OcrLanguages.IsSupported(baseline)) codes.Add(OcrLanguages.Normalize(baseline));
            foreach (string extra in new[] { "fa", "en", "ru", "zh" })
                if (!codes.Contains(extra)) codes.Add(extra);
            // Keep enough resolution for the probe to read the text: the variants carry ~24 px text,
            // so a fixed 1100 px cap would shrink large captures back to noise.
            int longest = Math.Max(variants[0].Width, variants[0].Height);
            int probeLimit = Math.Max(1100, (int)Math.Round(longest * 0.65));
            byte[] png = OcrImage.DownscalePng(variants[0].Png, probeLimit);
            var probes = new List<(OcrScript Script, double Score, double Confidence, string Text)>();
            foreach (string code in codes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (stopwatch.Elapsed > MaxRecognitionTime / 3) break;
                if (!OcrLanguages.TryGetModel(code, out string model)) continue;
                EnsureAssets(new[] { model }, includeOsd: false);
                PrepareNativePath();
                using var engine = new TesseractEngine(TessdataDirectory, model, EngineMode.LstmOnly);
                using Pix pix = Pix.LoadFromMemory(png);
                using Tesseract.Page page = engine.Process(pix, PageSegMode.Auto);
                string text = NormalizeText(page.GetText() ?? string.Empty);
#if DEBUG
                try
                {
                    using ResultIterator probeLines = page.GetIterator();
                    probeLines.Begin();
                    do
                    {
                        string probeLine = (probeLines.GetText(PageIteratorLevel.TextLine) ?? string.Empty).Trim();
                        if (probeLine.Length > 0)
                            OcrDebug.Log($"probeline code={code} conf={probeLines.GetConfidence(PageIteratorLevel.TextLine):0} text={probeLine}");
                    } while (probeLines.Next(PageIteratorLevel.TextLine));
                }
                catch { }
#endif
                OcrScript script = OcrCandidateScorer.ExpectedScript(code);
                if (script == OcrScript.None) continue;
                double confidence = page.GetMeanConfidence() * 100.0;
                double score = OcrCandidateScorer.ProbeScore(text, code, confidence);
                OcrDebug.Log($"probe code={code} score={score:0.0} conf={confidence:0} text={text.Replace("\r", "").Replace("\n", " | ")}");
                if (score > 0) probes.Add((script, score, confidence, text));
            }
            if (probes.Count == 0) return OcrScript.None;
            OcrScript flags = OcrCandidateScorer.SelectProbeScripts(probes);
            if (flags != OcrScript.None) return flags;
            return probes.OrderByDescending(p => p.Score).First().Script;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return OcrScript.None;
        }
    }

    private static List<string> NormalizeSelection(IReadOnlyList<string>? languages, string fallback)
    {
        var selected = new List<string>();
        if (languages is not null)
        {
            foreach (string code in languages)
            {
                if (!OcrLanguages.IsSupported(code)) continue;
                string normalized = OcrLanguages.Normalize(code);
                if (!selected.Contains(normalized)) selected.Add(normalized);
            }
        }
        if (selected.Count == 0) selected.Add(OcrLanguages.Normalize(fallback));
        return selected;
    }

    private static bool SameLanguages(IReadOnlyList<string> left, IReadOnlyList<string> right) =>
        left.Count == right.Count && !left.Except(right).Any();

    public static BitmapSource LoadImageFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            throw new OcrException(OcrError.InvalidImage, "Image file was not found.");
        var info = new FileInfo(path);
        if (info.Length <= 0 || info.Length > 30 * 1024 * 1024)
            throw new OcrException(OcrError.InvalidImage, "Image file size is invalid.");
        try
        {
            using var stream = File.OpenRead(path);
            // Read only the header first so an oversized image is rejected before it is fully decoded.
            BitmapDecoder header = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            BitmapFrame headerFrame = header.Frames[0];
            if (!OcrLanguages.IsValidImageSize(headerFrame.PixelWidth, headerFrame.PixelHeight))
                throw new OcrException(OcrError.TooLarge, "Image dimensions exceed the OCR limit.");
            stream.Position = 0;
            BitmapDecoder decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            BitmapFrame frame = decoder.Frames[0];
            BitmapSource copy = frame.Clone();
            copy.Freeze();
            return copy;
        }
        catch (OcrException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new OcrException(OcrError.InvalidImage, "Image could not be decoded.", ex);
        }
    }

    public static byte[] PngFromBitmapSource(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static void PrepareNativePath()
    {
        TesseractEnviornment.CustomSearchPath = NativeRoot;
        // Windows resolves the CRT imports of the bundled native DLLs (MSVCP140/VCRUNTIME140) by bare
        // name through the default search order, where the app directory comes first. Preload the
        // hash-verified copies from the extracted native directory by absolute path, so a planted
        // app-directory copy is never chosen.
        foreach (string name in new[] { "vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll" })
        {
            string path = Path.Combine(NativeDirectory, name);
            if (File.Exists(path))
            {
                try { LoadLibraryW(path); } catch { }
            }
        }
        string currentPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        if (!currentPath.Split(Path.PathSeparator).Any(p =>
                string.Equals(p.TrimEnd('\\'), NativeDirectory.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
            Environment.SetEnvironmentVariable("PATH", NativeDirectory + Path.PathSeparator + currentPath,
                EnvironmentVariableTarget.Process);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryW(string fileName);

    private static void EnsureAssets(IEnumerable<string> models, bool includeOsd)
    {
        lock (AssetGate)
        {
            Directory.CreateDirectory(TessdataDirectory);
            Directory.CreateDirectory(NativeDirectory);
            foreach ((string name, string hash) in NativeFiles)
                EnsureResource("Assets/Ocr/native/" + name, Path.Combine(NativeDirectory, name), hash);

            var required = new List<string>(models);
            if (includeOsd && !required.Contains(OcrLanguages.OsdModel, StringComparer.OrdinalIgnoreCase))
                required.Add(OcrLanguages.OsdModel);
            foreach (string model in required)
            {
                if (!ModelHashes.TryGetValue(model, out string? hash))
                    throw new OcrException(OcrError.AssetsMissing, "OCR model is not available: " + model);
                EnsureResource("Assets/Ocr/tessdata/" + model + ".traineddata",
                    Path.Combine(TessdataDirectory, model + ".traineddata"), hash);
            }
        }
    }

    private static void EnsureResource(string resourcePath, string targetPath, string expectedHash)
    {
        long epoch = Volatile.Read(ref _assetEpoch);
        if (VerifiedAssets.TryGetValue(targetPath, out long verifiedEpoch) && verifiedEpoch == epoch) return;
        try
        {
            if (File.Exists(targetPath) && string.Equals(HashFile(targetPath), expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                VerifiedAssets[targetPath] = epoch;
                return;
            }
        }
        catch
        {
            // Re-extract below.
        }

        var uri = new Uri("pack://application:,,,/TypeFixer;component/" + resourcePath, UriKind.Absolute);
        using Stream? stream = System.Windows.Application.GetResourceStream(uri)?.Stream;
        if (stream is null)
            throw new OcrException(OcrError.AssetsMissing, "Bundled OCR resource is missing: " + resourcePath);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        byte[] bytes = memory.ToArray();
        string actual = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        if (!string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new OcrException(OcrError.AssetsMissing, "Bundled OCR resource failed integrity verification: " + resourcePath);
        try
        {
            AtomicFile.WriteAllBytes(targetPath, bytes);
            VerifiedAssets[targetPath] = epoch;
        }
        catch (Exception ex)
        {
            throw new OcrException(OcrError.AssetsMissing, "OCR resource could not be extracted.", ex);
        }
    }

    private static string HashFile(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static string NormalizeText(string text) => NormalizeText(text, Array.Empty<string>());

    private static string NormalizeText(string text, IReadOnlyList<string> selected)
    {
        bool persian = selected.Contains("fa", StringComparer.OrdinalIgnoreCase) &&
                       !selected.Contains("ar", StringComparer.OrdinalIgnoreCase);
        string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = new List<string>();
        foreach (string line in normalized.Split('\n'))
        {
            string clean = StripBidi(line).Trim();
            string separated = OcrLanguageDetector.SeparateScriptRuns(persian ? OcrLanguageDetector.NormalizePersian(clean) : clean);
            lines.Add(persian ? PersianizeDigits(separated) : separated);
        }
        while (lines.Count > 0 && lines[0].Length == 0) lines.RemoveAt(0);
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        var compact = new List<string>(lines.Count);
        int blankRun = 0;
        foreach (string line in lines)
        {
            if (line.Length == 0)
            {
                blankRun++;
                if (blankRun > 1) continue;
            }
            else
            {
                blankRun = 0;
            }
            compact.Add(line);
        }
        return string.Join(Environment.NewLine, compact);
    }

    /// <summary>
    /// In a line that contains Arabic-script text, ASCII digits in tokens without Latin letters are
    /// rewritten as Persian digits (the Arabic model sometimes emits a mixed "1۴" for ۱۴). Tokens
    /// containing Latin letters (URLs, shortcut names, code words) are left untouched.
    /// </summary>
    private static string PersianizeDigits(string line)
    {
        bool hasArabic = false, hasAsciiDigit = false;
        foreach (char c in line)
        {
            if (OcrLanguageDetector.IsArabicLetter(c)) hasArabic = true;
            else if (c is >= '0' and <= '9') hasAsciiDigit = true;
            if (hasArabic && hasAsciiDigit) break;
        }
        if (!hasArabic || !hasAsciiDigit) return line;
        var builder = new StringBuilder(line.Length);
        int index = 0;
        while (index < line.Length)
        {
            int end = index;
            while (end < line.Length && !char.IsWhiteSpace(line[end])) end++;
            string token = line.Substring(index, end - index);
            bool tokenHasLatin = false;
            foreach (char c in token)
            {
                if (OcrLanguageDetector.IsLatinLetter(c)) { tokenHasLatin = true; break; }
            }
            if (tokenHasLatin)
            {
                builder.Append(token);
            }
            else
            {
                foreach (char c in token)
                    builder.Append(c is >= '0' and <= '9' ? (char)('\u06F0' + (c - '0')) : c);
            }
            if (end < line.Length) builder.Append(line[end]);
            index = end + 1;
        }
        return builder.ToString();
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
}

public static class OcrImage
{
    private const int MaxOcrPixels = 12_000_000;

    public static IReadOnlyList<OcrVariant> PrepareVariants(BitmapSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!OcrLanguages.IsValidImageSize(source.PixelWidth, source.PixelHeight))
            throw new OcrException(OcrError.TooLarge, "Image dimensions exceed the OCR limit.");

        int width = source.PixelWidth;
        int height = source.PixelHeight;
        double scale = EstimateScale(source, width, height, out int lineHeight);
        scale = FitScale(scale, width, height, MaxOcrPixels);
        // Local background cells must be larger than a text line, otherwise the glyphs themselves
        // end up in the background estimate and spaces and thin strokes get washed out.
        int cell = lineHeight > 0 ? Math.Max(24, (int)Math.Round(lineHeight * scale * 2.0)) : 0;
        int scaledWidth = Math.Max(1, (int)Math.Round(width * scale));
        int scaledHeight = Math.Max(1, (int)Math.Round(height * scale));
        int margin = Math.Max(16, (int)Math.Round(20 * scale));
        int totalWidth = scaledWidth + margin * 2;
        int totalHeight = scaledHeight + margin * 2;

        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new System.Windows.Rect(0, 0, totalWidth, totalHeight));
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            dc.DrawImage(source, new System.Windows.Rect(margin, margin, scaledWidth, scaledHeight));
        }
        var bitmap = new RenderTargetBitmap(totalWidth, totalHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();

        int stride = totalWidth * 4;
        var pixels = new byte[stride * totalHeight];
        bitmap.CopyPixels(pixels, stride, 0);
        byte[] gray = OcrPreprocess.ToGrayscale(pixels, totalWidth, totalHeight);
        byte[] rawGray = gray;
        // Polarity is judged on the content rectangle only; the white margin would otherwise
        // outvote a small dark capture and skip the inversion.
        double contentMean = OcrPreprocess.RegionMean(gray, totalWidth, margin, margin, scaledWidth, scaledHeight);
        bool mixedBackground = OcrPreprocess.HasMixedBackground(gray, totalWidth, margin, margin, scaledWidth, scaledHeight);
        bool darkContent = OcrPreprocess.ShouldInvert(rawGray, totalWidth, totalHeight, margin, margin, scaledWidth, scaledHeight);
        if (darkContent)
        {
            gray = OcrPreprocess.Invert(gray);
            OcrPreprocess.ClearBorder(gray, totalWidth, totalHeight, margin);
        }
        bool addInverted = mixedBackground || (!darkContent && contentMean >= 100.0 && contentMean <= 160.0);
        OcrService.OcrDebug.Log($"prep scale={scale:0.0##} line={lineHeight} cell={cell} mean={contentMean:0} dark={darkContent} mixed={mixedBackground} invert={addInverted} size={totalWidth}x{totalHeight}");

        // Variants built from the raw buffers below use these pre-rotation dimensions; only the
        // normalized/binary/inverted path follows the deskew rotation.
        int rawWidth = totalWidth;
        int rawHeight = totalHeight;
        // ContrastStretch is only for genuinely low-contrast captures: on a normal page it maps a
        // filled coloured button/panel (the darkest 0.2% of pixels) to solid black and hides its text.
        int rangeLo = 255, rangeHi = 0;
        for (int i = 0; i < gray.Length; i += 7)
        {
            byte value = gray[i];
            if (value < rangeLo) rangeLo = value;
            if (value > rangeHi) rangeHi = value;
        }
        byte[] contrast = rangeHi - rangeLo < 110 ? OcrPreprocess.ContrastStretch(gray) : gray;
        byte[] normalized = OcrPreprocess.NormalizeBackground(contrast, totalWidth, totalHeight, cell);
        double skew = OcrPreprocess.EstimateSkew(normalized, totalWidth, totalHeight);
        OcrService.OcrDebug.Log($"prep skew={skew:0.0}");
        if (Math.Abs(skew) >= 0.5)
        {
            normalized = OcrPreprocess.Rotate(normalized, totalWidth, totalHeight, skew, out int rotatedWidth, out int rotatedHeight);
            totalWidth = rotatedWidth;
            totalHeight = rotatedHeight;
        }

        byte[] binary = OcrPreprocess.Binarize(normalized, totalWidth, totalHeight, cell);
        OcrPreprocess.RemoveSpeckles(binary, totalWidth, totalHeight);

        var variants = new List<OcrVariant>
        {
            new("normalized", GrayToPng(normalized, totalWidth, totalHeight), totalWidth, totalHeight),
            new("binary", GrayToPng(binary, totalWidth, totalHeight), totalWidth, totalHeight)
        };
        if (addInverted)
        {
            // Mixed light/dark areas or a borderline mean: try the opposite polarity as well.
            variants.Add(new OcrVariant("inverted", GrayToPng(OcrPreprocess.Invert(normalized), totalWidth, totalHeight), totalWidth, totalHeight));
        }
        // Inverted ink: dark/coloured panels with light text (white on a blue button), light/pastel
        // panels with brighter text, or, after the global inversion of a dark page, light panels
        // inside it. PolarityNormalize maps those regions to dark-on-white with smooth edges.
        if (OcrPreprocess.HasInvertedRegions(gray, rawWidth, rawHeight, margin, margin, scaledWidth, scaledHeight))
        {
            byte[] polarityRaw = OcrPreprocess.PolarityNormalize(gray, rawWidth, rawHeight, 0, 0, rawWidth, rawHeight, out bool anyFlipped, cell);
            if (anyFlipped)
            {
                // After the polarity map the image is dark-on-white again, so a contrast stretch is
                // safe here and turns anti-aliased grey glyph strokes (white text scaled 1.5x) black.
                byte[] polarity = OcrPreprocess.NormalizeBackground(OcrPreprocess.ContrastStretch(polarityRaw), rawWidth, rawHeight, cell);
                variants.Add(new OcrVariant("polarnorm", GrayToPng(polarity, rawWidth, rawHeight), rawWidth, rawHeight));
            }
        }
        // Coloured ink whose luma matches the background vanishes in a plain luma conversion;
        // the darkest (or brightest) channel keeps it readable.
        if (OcrPreprocess.HasLowLumaColor(pixels, rawWidth, rawHeight, margin, margin, scaledWidth, scaledHeight))
        {
            OcrGrayMode mode = darkContent ? OcrGrayMode.MaxChannel : OcrGrayMode.MinChannel;
            byte[] colorGray = OcrPreprocess.ToGrayscale(pixels, rawWidth, rawHeight, mode);
            if (darkContent) colorGray = OcrPreprocess.Invert(colorGray);
            byte[] chroma = OcrPreprocess.NormalizeBackground(OcrPreprocess.ContrastStretch(colorGray), rawWidth, rawHeight, cell);
            variants.Add(new OcrVariant("chroma", GrayToPng(chroma, rawWidth, rawHeight), rawWidth, rawHeight));
        }
        OcrService.OcrDebug.Log($"prep variants={string.Join(",", variants.Select(v => v.Name))}");
        foreach (OcrVariant variant in variants)
            OcrService.OcrDebug.Dump("variant-" + variant.Name, variant.Png);
        return variants;
    }

    /// <summary>
    /// Scales by the measured text line height (target ~24 px of ink height) so small text in a
    /// large capture is enlarged for Tesseract; falls back to the old size tiers when the image
    /// has no measurable lines.
    /// </summary>
    private static double EstimateScale(BitmapSource source, int width, int height, out int lineHeight)
    {
        lineHeight = 0;
        // Debug-only override used by the QA experiments.
        string? forced = Environment.GetEnvironmentVariable("TYPEFIXER_OCR_SCALE");
        if (double.TryParse(forced, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double forcedScale) &&
            forcedScale >= 0.5 && forcedScale <= 6)
            return forcedScale;
        if ((long)width * height <= 8_000_000)
        {
            try
            {
                byte[] pixels = CopyPixels(source);
                int measured = OcrPreprocess.EstimateTextHeight(OcrPreprocess.ToGrayscale(pixels, width, height), width, height);
                if (measured >= 5)
                {
                    lineHeight = measured;
                    return Math.Clamp(Math.Round(24.0 / measured * 2, MidpointRounding.AwayFromZero) / 2, 1.0, 4.0);
                }
            }
            catch
            {
                // Fall back to the size tiers below.
            }
        }
        int longest = Math.Max(width, height);
        return longest < 600 ? 3.0 : longest < 1200 ? 2.0 : longest < 2200 ? 1.5 : 1.0;
    }

    private static byte[] CopyPixels(BitmapSource source)
    {
        BitmapSource bgra = source.Format == PixelFormats.Pbgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
        int stride = bgra.PixelWidth * 4;
        var pixels = new byte[stride * bgra.PixelHeight];
        bgra.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    public static byte[] PreparePng(BitmapSource source) => PrepareVariants(source)[0].Png;

    /// <summary>Returns a copy whose longest side is at most <paramref name="maxDimension"/> pixels.</summary>
    public static byte[] DownscalePng(byte[] pngBytes, int maxDimension)
    {
        BitmapSource source = LoadFromPng(pngBytes);
        int max = Math.Max(source.PixelWidth, source.PixelHeight);
        if (max <= maxDimension || maxDimension < 64) return pngBytes;
        double scale = maxDimension / (double)max;
        var scaled = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        scaled.Freeze();
        return OcrService.PngFromBitmapSource(scaled);
    }

    public static byte[] CropPng(byte[] pngBytes, int x1, int y1, int x2, int y2, int padding = 6)
    {
        BitmapSource source = LoadFromPng(pngBytes);
        int left = Math.Min(x1, x2) - padding;
        int top = Math.Min(y1, y2) - padding;
        int right = Math.Max(x1, x2) + padding;
        int bottom = Math.Max(y1, y2) + padding;
        left = Math.Clamp(left, 0, Math.Max(0, source.PixelWidth - 1));
        top = Math.Clamp(top, 0, Math.Max(0, source.PixelHeight - 1));
        right = Math.Clamp(right, left + 1, source.PixelWidth);
        bottom = Math.Clamp(bottom, top + 1, source.PixelHeight);
        var crop = new CroppedBitmap(source, new Int32Rect(left, top, right - left, bottom - top));
        crop.Freeze();
        return OcrService.PngFromBitmapSource(crop);
    }

    public static byte[] PrepareColorPng(BitmapSource source, int maxDimension)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (maxDimension < 64) maxDimension = 64;
        int width = source.PixelWidth;
        int height = source.PixelHeight;
        const int margin = 12;
        int inner = Math.Max(1, maxDimension - margin * 2);
        double scale = Math.Min(1.0, inner / (double)Math.Max(width, height));
        int scaledWidth = Math.Max(1, (int)Math.Round(width * scale));
        int scaledHeight = Math.Max(1, (int)Math.Round(height * scale));
        int totalWidth = scaledWidth + margin * 2;
        int totalHeight = scaledHeight + margin * 2;
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new System.Windows.Rect(0, 0, totalWidth, totalHeight));
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            dc.DrawImage(source, new System.Windows.Rect(margin, margin, scaledWidth, scaledHeight));
        }
        var bitmap = new RenderTargetBitmap(totalWidth, totalHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return OcrService.PngFromBitmapSource(bitmap);
    }

    private static double FitScale(double scale, int width, int height, long maxPixels)
    {
        while (scale > 0.25 && ((long)Math.Round(width * scale) * (long)Math.Round(height * scale) > maxPixels ||
                                Math.Max(width * scale, height * scale) > 5000))
            scale *= 0.9;
        return scale;
    }

    private static byte[] GrayToPng(byte[] gray, int width, int height)
    {
        int stride = width;
        BitmapSource bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null, gray, stride);
        bitmap.Freeze();
        return OcrService.PngFromBitmapSource(bitmap);
    }

    public static BitmapSource LoadFromPng(byte[] pngBytes)
    {
        using var stream = new MemoryStream(pngBytes, writable: false);
        BitmapDecoder decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapFrame frame = decoder.Frames[0];
        BitmapSource copy = frame.Clone();
        copy.Freeze();
        return copy;
    }
}
