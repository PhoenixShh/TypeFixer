using System.Text;
using TypeFlow.Core;
using Xunit;

namespace TypeFlow.Tests;

public sealed class OcrAndBrandingTests
{
    [Fact]
    public void LanguageSelectionParsesAndNormalizesValues()
    {
        Assert.Equal(new[] { "fa", "en" }, OcrLanguageDetector.ParseSelection("fa+en, fa", "fa"));
        Assert.Equal(new[] { "en" }, OcrLanguageDetector.ParseSelection("", "en"));
        Assert.Equal(new[] { "fa" }, OcrLanguageDetector.ParseSelection("he, xx", "fa"));
        Assert.Equal("fas+eng", OcrLanguageDetector.ToEngineLanguage(new[] { "fa", "en", "fa" }));
        Assert.Equal("fa+en", OcrLanguageDetector.FormatCodes(new[] { "fa", "en", "fa" }));
    }

    [Fact]
    public void LanguageSuggestionsHandleMixedAndLatinLanguages()
    {
        IReadOnlyList<string> mixed = OcrLanguageDetector.Suggest("سلام دنیا Hello 123", "fa");
        Assert.Contains("fa", mixed);
        Assert.Contains("en", mixed);

        IReadOnlyList<string> german = OcrLanguageDetector.Suggest("Guten Morgen 654", "fa");
        Assert.Contains("de", german);
        Assert.DoesNotContain("fr", german);

        IReadOnlyList<string> arabic = OcrLanguageDetector.Suggest("مرحبا بالعالم 789", "fa");
        Assert.Contains("ar", arabic);

        // Auto mode no longer falls back to a four-model pass: baseline + English at most.
        IReadOnlyList<string> fallback = OcrLanguageDetector.SuggestFromScripts(OcrScript.None, "fa");
        Assert.Equal(new[] { "fa", "en" }, fallback);
        Assert.Equal(new[] { "en" }, OcrLanguageDetector.SuggestFromScripts(OcrScript.None, "en"));
        Assert.Equal(new[] { "en" }, OcrLanguageDetector.SuggestFromScripts(OcrScript.Latin, "fa"));
        // Arabic-script pages load only the Arabic model; English joins only when the probe also
        // found Latin evidence (the confidence-aware selector decides that).
        Assert.Equal(new[] { "fa" }, OcrLanguageDetector.SuggestFromScripts(OcrScript.Arabic, "fa"));
        Assert.Equal(new[] { "fa", "en" }, OcrLanguageDetector.SuggestFromScripts(OcrScript.Arabic | OcrScript.Latin, "fa"));

        Assert.Equal(OcrScript.Latin, OcrLanguageDetector.FromOsdScript("Latin"));
        Assert.Equal(OcrScript.Arabic, OcrLanguageDetector.FromOsdScript("Arabic"));
        Assert.Equal(OcrScript.Han, OcrLanguageDetector.FromOsdScript("HanS"));
    }

    [Fact]
    public void GrayscaleFlattensTransparentPixelsOverWhite()
    {
        byte[] bgra = { 0, 0, 0, 0, 255, 255, 255, 255, 10, 20, 30, 255 };
        byte[] gray = OcrPreprocess.ToGrayscale(bgra, 3, 1);
        Assert.Equal(255, gray[0]);
        Assert.Equal(255, gray[1]);
        Assert.True(gray[2] < 30);
    }

    [Fact]
    public void ContrastStretchRestoresLightBackgroundText()
    {
        const int width = 100, height = 20;
        var gray = new byte[width * height];
        for (int i = 0; i < gray.Length; i++) gray[i] = 236;
        for (int y = 5; y < 15; y++)
            for (int x = 10; x < 90; x++)
                gray[y * width + x] = 158;
        byte[] stretched = OcrPreprocess.ContrastStretch(gray);
        Assert.True(stretched[0] > 235);
        Assert.True(stretched[10 * width + 50] < 40);
    }

    [Fact]
    public void BackgroundNormalizationFlattensGradient()
    {
        const int width = 120, height = 40;
        var gray = new byte[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                gray[y * width + x] = (byte)(175 + x * 60 / width);
        for (int y = 14; y < 26; y++)
            for (int x = 40; x < 80; x++)
                gray[y * width + x] = 45;
        byte[] normalized = OcrPreprocess.NormalizeBackground(OcrPreprocess.ContrastStretch(gray), width, height);
        Assert.True(normalized[0] > 245);
        Assert.True(normalized[width - 1] > 245);
        Assert.True(normalized[20 * width + 60] < 80);
    }

    [Fact]
    public void BinarizeAndRemoveSpecklesKeepsTextAndDropsIsolatedDot()
    {
        const int width = 60, height = 40;
        var gray = new byte[width * height];
        Array.Fill(gray, (byte)250);
        for (int y = 10; y < 30; y++)
            for (int x = 10; x < 30; x++)
                gray[y * width + x] = 10;
        gray[3 * width + 45] = 5;
        byte[] binary = OcrPreprocess.Binarize(gray, width, height);
        OcrPreprocess.RemoveSpeckles(binary, width, height);
        Assert.Equal(0, binary[20 * width + 20]);
        Assert.Equal(255, binary[3 * width + 45]);
        Assert.Equal(255, binary[0]);
    }

    [Fact]
    public void DeskewEstimateAndRotateLevelASlopedLine()
    {
        const int width = 500, height = 260;
        var gray = new byte[width * height];
        Array.Fill(gray, (byte)255);
        double slope = Math.Tan(2.0 * Math.PI / 180.0);
        foreach (int baseY in new[] { 35, 80, 125, 170, 215 })
        {
            for (int x = 30; x < 470; x++)
            {
                int y = (int)Math.Round(baseY + (x - 250) * slope);
                for (int dy = -1; dy <= 1; dy++)
                    if (y + dy >= 0 && y + dy < height) gray[(y + dy) * width + x] = 0;
            }
        }
        double angle = OcrPreprocess.EstimateSkew(gray, width, height);
        Assert.InRange(angle, -3.0, -1.0);
        byte[] rotated = OcrPreprocess.Rotate(gray, width, height, angle, out int rw, out int rh);
        double remaining = OcrPreprocess.EstimateSkew(rotated, rw, rh);
        Assert.InRange(remaining, -0.6, 0.6);
    }

    [Fact]
    public void BackupRecognizesNewAndLegacyFormats()
    {
        Assert.True(BackupService.IsSupportedFormat(BackupService.FormatId));
        Assert.True(BackupService.IsSupportedFormat(BackupService.LegacyFormatId));
        Assert.True(BackupService.IsSupportedFormat(BackupService.OldestFormatId));
        Assert.False(BackupService.IsSupportedFormat("other-format"));
        Assert.Equal("typefixer-backup", BackupService.FormatId);
        Assert.Equal("typefixer-backup", BackupService.LegacyFormatId);
        Assert.Equal("typeflow-backup", BackupService.OldestFormatId);
    }

    [Fact]
    public void BackupRestoresLegacyEnvelopes()
    {
        foreach (string format in new[] { "typefixer-backup", "typeflow-backup" })
        {
            string dir = Path.Combine(Path.GetTempPath(), "typefixer-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "legacy.lnbak");
                const string password = "correct horse battery";
                byte[] current = BackupService.Create(new AppSettings { OcrLanguage = "en" }, new[] { "hello" }, "1.4.0", BackupProtection.Password, password);
                string legacyJson = ReEncryptWithLegacyFormat(current, format, password);
                File.WriteAllBytes(path, Encoding.UTF8.GetBytes(legacyJson));
                BackupData restored = BackupService.RestoreFile(path, password);
                Assert.Equal("en", restored.Settings.OcrLanguage);
                Assert.Equal("hello", restored.Snippets[0]);
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }
    }

    private static string ReEncryptWithLegacyFormat(byte[] current, string format, string password)
    {
        System.Text.Json.Nodes.JsonNode? root = System.Text.Json.Nodes.JsonNode.Parse(current);
        System.Text.Json.Nodes.JsonObject envelope = root!.AsObject();
        string currentFormat = envelope["Format"]!.GetValue<string>();
        string version = envelope["Version"]!.GetValue<int>().ToString(System.Globalization.CultureInfo.InvariantCulture);
        string createdUtc = envelope["CreatedUtc"]!.GetValue<string>();
        string appVersion = envelope["AppVersion"]!.GetValue<string>();
        string protection = envelope["Protection"]!.GetValue<string>();
        string kdf = envelope["Kdf"]!.GetValue<string>();
        int iterations = envelope["Iterations"]!.GetValue<int>();
        string salt = envelope["Salt"]!.GetValue<string>();
        string nonce = envelope["Nonce"]!.GetValue<string>();
        byte[] cipherAndTag = Convert.FromBase64String(envelope["Ciphertext"]!.GetValue<string>());

        string Aad(string fmt) => string.Join("\n", fmt, version, createdUtc, appVersion, protection, kdf,
            iterations.ToString(System.Globalization.CultureInfo.InvariantCulture), salt, nonce);
        byte[] key = System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password), Convert.FromBase64String(salt), iterations,
            System.Security.Cryptography.HashAlgorithmName.SHA256, 32);
        byte[] nonceBytes = Convert.FromBase64String(nonce);
        byte[] plain = new byte[cipherAndTag.Length - 16];
        using (var aes = new System.Security.Cryptography.AesGcm(key, 16))
            aes.Decrypt(nonceBytes, cipherAndTag[..^16], cipherAndTag[^16..], plain, Encoding.UTF8.GetBytes(Aad(currentFormat)));
        byte[] newCipher = new byte[plain.Length];
        byte[] newTag = new byte[16];
        using (var aes = new System.Security.Cryptography.AesGcm(key, 16))
            aes.Encrypt(nonceBytes, plain, newCipher, newTag, Encoding.UTF8.GetBytes(Aad(format)));
        envelope["Format"] = format;
        envelope["Ciphertext"] = Convert.ToBase64String(newCipher.Concat(newTag).ToArray());
        return envelope.ToJsonString();
    }

    [Fact]
    public void CandidateScorerPrefersMatchingScriptAndCleanerText()
    {
        Assert.Equal(OcrScript.Arabic, OcrCandidateScorer.ExpectedScript("fa+en") & OcrScript.Arabic);
        Assert.Equal(OcrScript.Latin, OcrCandidateScorer.ExpectedScript("fa+en") & OcrScript.Latin);
        Assert.Equal(OcrScript.Cyrillic, OcrCandidateScorer.ExpectedScript("ru"));
        Assert.Equal(OcrScript.Han, OcrCandidateScorer.ExpectedScript("zh"));

        double clean = OcrCandidateScorer.Score("Hello World 456", "en", 80);
        double garbled = OcrCandidateScorer.Score("H3ll0 W0rld \uFFFD\uFFFD", "en", 80);
        Assert.True(clean > garbled);
        double persianWithEnglishModel = OcrCandidateScorer.Score("سلام دنیا ۱۲۳", "en", 85);
        double persianWithPersianModel = OcrCandidateScorer.Score("سلام دنیا ۱۲۳", "fa", 85);
        Assert.True(persianWithPersianModel > persianWithEnglishModel);
        Assert.True(OcrCandidateScorer.Score("", "en", 90) < OcrCandidateScorer.Score("A", "en", 0));
        Assert.True(OcrCandidateScorer.Score("Hello World", "en", 90) > OcrCandidateScorer.Score("Hello World", "en", 20));
    }

    [Fact]
    public void CandidateScorerGivesNoFlatBonusWithoutConfidence()
    {
        double noConfidence = OcrCandidateScorer.Score("Hello World", "en", 0);
        double withConfidence = OcrCandidateScorer.Score("Hello World", "en", 80);
        Assert.True(withConfidence > noConfidence + 20);
        // An English recognizer's Latin garbage on Persian text must not outrank the Persian result.
        Assert.True(OcrCandidateScorer.Score("سلام دنیا", "fa", 80) > OcrCandidateScorer.Score("Ls> Hello", "fa+en", 0));
        Assert.True(OcrCandidateScorer.Score("سلام دنیا", "fa", 0) > OcrCandidateScorer.Score("سلام دنیا", "en", 0));
    }

    [Fact]
    public void PolarityAndMixedBackgroundUseTheContentRegion()
    {
        const int width = 100, height = 60, margin = 20;
        var gray = new byte[width * height];
        Array.Fill(gray, (byte)255);
        for (int y = margin; y < height - margin; y++)
            for (int x = margin; x < width - margin; x++)
                gray[y * width + x] = 20;
        Assert.True(OcrPreprocess.IsDarkRegion(gray, width, margin, margin, width - 2 * margin, height - 2 * margin));
        Assert.False(OcrPreprocess.IsDarkBackground(gray));
        Assert.False(OcrPreprocess.HasMixedBackground(gray, width, margin, margin, width - 2 * margin, height - 2 * margin));

        var split = new byte[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                split[y * width + x] = (byte)(x < width / 2 ? 250 : 20);
        Assert.True(OcrPreprocess.HasMixedBackground(split, width, 0, 0, width, height));
    }

    [Fact]
    public void SkewEstimatorIgnoresDarkPanels()
    {
        const int width = 300, height = 200;
        var gray = new byte[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                gray[y * width + x] = (byte)((x / 37 + y / 29) % 2 == 0 ? 30 : 45);
        Assert.Equal(0, OcrPreprocess.EstimateSkew(gray, width, height));
    }

    [Fact]
    public void ProbeScorePrefersRealScriptLettersOverWrongScriptNoise()
    {
        double russian = OcrCandidateScorer.ProbeScore("Привет мир 321", "ru", 70);
        double persian = OcrCandidateScorer.ProbeScore("سلام دنیا 123", "fa", 64);
        double persianDigitsNoise = OcrCandidateScorer.ProbeScore("1 م۱۷۷۵۱۱0۷۵۵۲", "fa", 40);
        Assert.True(russian > 25);
        Assert.True(persian > 25);
        Assert.Equal(-100, persianDigitsNoise);
        // Family selection: Cyrillic lookalike garbage never joins a Latin winner, while real mixed
        // Arabic+Latin screenshots keep both families.
        Assert.Equal(OcrScript.Latin, OcrCandidateScorer.SelectProbeScripts(new[]
        {
            (OcrScript.Latin, 84.0), (OcrScript.Cyrillic, 78.0), (OcrScript.Arabic, -100.0)
        }));
        Assert.Equal(OcrScript.Arabic | OcrScript.Latin, OcrCandidateScorer.SelectProbeScripts(new[]
        {
            (OcrScript.Arabic, 62.0), (OcrScript.Latin, 60.0), (OcrScript.Cyrillic, 48.0)
        }));
        OcrScript ruFlags = OcrCandidateScorer.SelectProbeScripts(new[]
        {
            (OcrScript.Cyrillic, 68.0), (OcrScript.Latin, 54.0), (OcrScript.Arabic, 45.0)
        });
        Assert.True((ruFlags & OcrScript.Cyrillic) != 0);
        Assert.True((ruFlags & OcrScript.Arabic) == 0);
        Assert.Equal(OcrScript.None, OcrCandidateScorer.SelectProbeScripts(Array.Empty<(OcrScript, double)>()));
    }

    [Fact]
    public void TranslateTargetForRoutesByDirection()
    {
        Assert.Equal("en", WebLinks.TranslateTargetFor("سلام دنیا", "fa", biDirectional: true));
        Assert.Equal("fa", WebLinks.TranslateTargetFor("Hello world", "fa", biDirectional: true));
        Assert.Equal("fa", WebLinks.TranslateTargetFor("سلام دنیا", "fa", biDirectional: false));
        Assert.Equal("de", WebLinks.TranslateTargetFor("Hello world", "de", biDirectional: true));
        Assert.Equal("en", WebLinks.TranslateTargetFor("سلام", "de", biDirectional: true));
        Assert.Equal("fa", WebLinks.TranslateTargetFor(null, null, biDirectional: true));
    }

    [Fact]
    public void WindowFitChoosesSmallestWidthThatFitsWithoutScroll()
    {
        var measurements = new[] { (980.0, 1100.0), (1100.0, 900.0), (1180.0, 850.0) };
        WindowFitResult fit = WindowFit.Compute(measurements, 1920, 1032);
        Assert.Equal(1100, fit.Width);
        Assert.Equal(900, fit.Height);
        Assert.False(fit.NeedsScroll);
        Assert.Equal(1100, fit.MinWidth);
        Assert.Equal(900, fit.MinHeight);

        // Content taller than the work area at every width: clamp to work area and signal scrolling.
        WindowFitResult tall = WindowFit.Compute(new[] { (900.0, 1600.0), (1400.0, 1500.0) }, 1920, 1032);
        Assert.True(tall.NeedsScroll);
        Assert.Equal(1000, tall.Height); // 1032 - 2*16
        Assert.Equal(240, tall.MinHeight);

        // Small display clamps widths as well.
        WindowFitResult small = WindowFit.Compute(new[] { (1400.0, 650.0) }, 1366, 728);
        Assert.False(small.NeedsScroll);
        Assert.Equal(1334, small.Width); // 1366 - 2*16
        Assert.Equal(650, small.Height);

        WindowFitResult tallOnSmall = WindowFit.Compute(new[] { (1180.0, 850.0) }, 1366, 728);
        Assert.True(tallOnSmall.NeedsScroll);
        Assert.Equal(1180, tallOnSmall.Width);
        Assert.Equal(696, tallOnSmall.Height); // clamped to 728 - 32

        WindowFitResult empty = WindowFit.Compute(Array.Empty<(double, double)>(), 1920, 1032);
        Assert.Equal(320, empty.Width);
        Assert.Equal(240, empty.Height);
    }

    [Fact]
    public void AdaptiveThresholdAndLocalContrastHandleGradientBackground()
    {
        const int width = 160, height = 80;
        var gray = new byte[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                gray[y * width + x] = (byte)(150 + x * 80 / width);
        // Thin dark text-like strokes on a bright gradient background.
        for (int y = 38; y < 42; y++)
            for (int x = 30; x < 130; x++)
                gray[y * width + x] = 60;
        byte[] normalized = OcrPreprocess.LocalContrastNormalize(gray, width, height);
        Assert.True(normalized[5 * width + 10] > 100);
        Assert.True(normalized[40 * width + 80] < 90);
        byte[] binary = OcrPreprocess.AdaptiveThreshold(gray, width, height);
        Assert.Equal(0, binary[40 * width + 80]);
        Assert.Equal(255, binary[5 * width + 10]);
        Assert.Equal(255, binary[70 * width + 80]);
    }

    [Fact]
    public void SeparateScriptRunsInsertsSpacesAtEveryMixedBoundary()
    {
        Assert.Equal("Hello دنیا", OcrLanguageDetector.SeparateScriptRuns("Helloدنیا"));
        Assert.Equal("a ب c د", OcrLanguageDetector.SeparateScriptRuns("aبcد"));
        Assert.Equal("سلام Hello 123 دنیا", OcrLanguageDetector.SeparateScriptRuns("سلام Hello 123 دنیا"));
        Assert.Equal("Hello World", OcrLanguageDetector.SeparateScriptRuns("Hello World"));
        Assert.Equal("سلام دنیا", OcrLanguageDetector.SeparateScriptRuns("سلام دنیا"));
        Assert.Equal(string.Empty, OcrLanguageDetector.SeparateScriptRuns(""));
    }

    [Fact]
    public void NormalizePersianMapsArabicVariantsAndDropsDiacritics()
    {
        Assert.Equal("سلام ی ک ه شماره", OcrLanguageDetector.NormalizePersian("سلام ي ك ة شمارةٌ"));
        Assert.Equal("سلام دنیا", OcrLanguageDetector.NormalizePersian("سلام دنیا"));
        Assert.Equal("می‌شود", OcrLanguageDetector.NormalizePersian("می‌شود"));
    }

    [Fact]
    public void AttemptScorePrefersCompleteTextOverShortConfidentFragments()
    {
        string complete = "هوش مصنوعی به سامانه‌هایی گفته می‌شود که می‌توانند بیاموزند و تصمیم بگیرند";
        double full = OcrCandidateScorer.AttemptScore(complete, 70);
        double fragment = OcrCandidateScorer.AttemptScore("هوش مصنوعی", 96);
        Assert.True(full > fragment, $"{full} <= {fragment}");
        Assert.True(OcrCandidateScorer.AttemptScore("a b c i", 60) < OcrCandidateScorer.AttemptScore("abcd", 60));
        Assert.True(OcrCandidateScorer.AttemptScore(complete, 70, weakLines: 2) < full);
        Assert.True(OcrCandidateScorer.AttemptScore("", 90) < -500);
        Assert.True(OcrCandidateScorer.AttemptScore("###", 90) < -500);
    }

    [Fact]
    public void ProbeScoreNeedsRealWordsAndKeepsMinorityScripts()
    {
        // Garbage with no clean word of the script is not evidence.
        Assert.Equal(-100, OcrCandidateScorer.ProbeScore("5 06 0۲ 1251 ج وا 1۳5", "fa", 80));
        // Words that mix digits into the letters are garbage too.
        Assert.Equal(-100, OcrCandidateScorer.ProbeScore("8 ۱۵۲۵ ۲306و اعاعج۲", "fa", 60));
        Assert.True(OcrCandidateScorer.ProbeScore("سلام دنیا 123", "fa", 80) >= 48);
        Assert.True(OcrCandidateScorer.ProbeScore("你 好 世界 864", "zh", 90) > 0);

        OcrScript both = OcrCandidateScorer.SelectProbeScripts(new[] { (OcrScript.Arabic, 60.0), (OcrScript.Latin, 50.0) });
        Assert.True(both.HasFlag(OcrScript.Arabic) && both.HasFlag(OcrScript.Latin));
        OcrScript englishOnly = OcrCandidateScorer.SelectProbeScripts(new[] { (OcrScript.Arabic, 40.0), (OcrScript.Latin, 90.0) });
        Assert.Equal(OcrScript.Latin, englishOnly);
        OcrScript minorityQuote = OcrCandidateScorer.SelectProbeScripts(new[] { (OcrScript.Arabic, 55.0), (OcrScript.Latin, 300.0) });
        Assert.True(minorityQuote.HasFlag(OcrScript.Arabic) && minorityQuote.HasFlag(OcrScript.Latin));
        OcrScript cyrillicNoise = OcrCandidateScorer.SelectProbeScripts(new[] { (OcrScript.Latin, 50.0), (OcrScript.Cyrillic, 52.0) });
        Assert.Equal(OcrScript.Latin, cyrillicNoise);
        OcrScript chinese = OcrCandidateScorer.SelectProbeScripts(new[] { (OcrScript.Latin, 50.0), (OcrScript.Han, 57.0) });
        Assert.True(chinese.HasFlag(OcrScript.Han));
    }

    [Fact]
    public void ReadingOrderHandlesColumnsTablesAndLabelRows()
    {
        // Two RTL columns where the right column has two lines and the left one.
        var columns = new[]
        {
            new OcrTextSegment("right-1", 600, 10, 1000, 30),
            new OcrTextSegment("left-1", 0, 10, 400, 30),
            new OcrTextSegment("right-2", 600, 40, 1000, 60),
        };
        Assert.Equal(new[] { "right-1", "right-2", "left-1" }, OcrReadingOrder.Order(columns, rtl: true).Select(s => s.Text));

        // A table is read row by row, each row right to left.
        var table = new[]
        {
            new OcrTextSegment("name-1", 800, 10, 950, 30),
            new OcrTextSegment("count-1", 500, 10, 700, 30),
            new OcrTextSegment("state-1", 100, 10, 400, 30),
            new OcrTextSegment("name-2", 800, 60, 950, 80),
            new OcrTextSegment("count-2", 500, 60, 700, 80),
            new OcrTextSegment("state-2", 100, 60, 400, 80),
        };
        Assert.Equal(new[] { "name-1", "count-1", "state-1", "name-2", "count-2", "state-2" },
            OcrReadingOrder.Order(table, rtl: true).Select(s => s.Text));

        // Settings rows: label on the right, chip on the left, two rows.
        var rows = new[]
        {
            new OcrTextSegment("label-1", 500, 10, 800, 30),
            new OcrTextSegment("chip-1", 0, 10, 100, 30),
            new OcrTextSegment("label-2", 500, 60, 800, 80),
            new OcrTextSegment("chip-2", 0, 60, 100, 80),
        };
        Assert.Equal(new[] { "label-1", "chip-1", "label-2", "chip-2" },
            OcrReadingOrder.Order(rows, rtl: true).Select(s => s.Text));

        var ltr = new[]
        {
            new OcrTextSegment("left-1", 0, 10, 400, 30),
            new OcrTextSegment("right-1", 600, 10, 1000, 30),
            new OcrTextSegment("left-2", 0, 40, 400, 60),
        };
        Assert.Equal(new[] { "left-1", "left-2", "right-1" }, OcrReadingOrder.Order(ltr, rtl: false).Select(s => s.Text));
    }

    [Fact]
    public void TextHeightEstimateIgnoresSolidBlocksAndPolarityFollowsInk()
    {
        const int width = 400, height = 200;
        var gray = new byte[width * height];
        Array.Fill(gray, (byte)250);
        // Two text-like lines: sparse dark strokes 12 px tall.
        for (int y = 20; y < 32; y++)
            for (int x = 20; x < 360; x += 8)
                gray[y * width + x] = 30;
        for (int y = 50; y < 62; y++)
            for (int x = 20; x < 360; x += 8)
                gray[y * width + x] = 30;
        // A solid button: one filled rectangle 40 px tall.
        for (int y = 110; y < 150; y++)
            for (int x = 20; x < 140; x++)
                gray[y * width + x] = 40;
        int lineHeight = OcrPreprocess.EstimateTextHeight(gray, width, height);
        Assert.InRange(lineHeight, 10, 14);
        Assert.False(OcrPreprocess.ShouldInvert(gray, width, height, 0, 0, width, height));

        var dark = new byte[width * height];
        Array.Fill(dark, (byte)25);
        for (int y = 20; y < 32; y += 2)
            for (int x = 20; x < 360; x += 8)
                dark[y * width + x] = 230;
        Assert.True(OcrPreprocess.ShouldInvert(dark, width, height, 0, 0, width, height));

        var midGray = new byte[100 * 100];
        Array.Fill(midGray, (byte)110);
        for (int i = 20; i < 80; i++) midGray[50 * 100 + i] = 96;
        Assert.False(OcrPreprocess.ShouldInvert(midGray, 100, 100, 0, 0, 100, 100));
    }

    [Fact]
    public void PolarityNormalizeFlipsDarkPanelsAndColourContrastIsDetected()
    {
        const int width = 200, height = 100;
        var gray = new byte[width * height];
        Array.Fill(gray, (byte)245);
        for (int y = 40; y < 80; y++)
            for (int x = 20; x < 140; x++)
                gray[y * width + x] = 60;
        for (int y = 54; y < 66; y++)
            for (int x = 30; x < 130; x += 4)
                gray[y * width + x] = 240;
        Assert.True(OcrPreprocess.HasDarkIslands(gray, width, height, 0, 0, width, height));
        byte[] flipped = OcrPreprocess.PolarityNormalize(gray, width, height, 0, 0, width, height, out bool changed);
        Assert.True(changed);
        Assert.True(flipped[70 * width + 25] > 180);   // panel background became light
        Assert.True(flipped[54 * width + 30] < 80);    // panel text became dark
        Assert.Equal(245, flipped[5 * width + 5]);     // page outside untouched
        OcrPreprocess.ClearBorder(flipped, width, height, 4);
        Assert.Equal(255, flipped[0]);
        Assert.Equal(255, flipped[2 * width + 100]);

        // A red block on a grey background of similar luma is low-contrast colour ink.
        var bgra = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            bgra[i * 4] = 110; bgra[i * 4 + 1] = 110; bgra[i * 4 + 2] = 110; bgra[i * 4 + 3] = 255;
        }
        for (int y = 30; y < 70; y++)
            for (int x = 20; x < 180; x++)
            {
                int p = (y * width + x) * 4;
                bgra[p] = 43; bgra[p + 1] = 57; bgra[p + 2] = 192;
            }
        Assert.True(OcrPreprocess.HasLowLumaColor(bgra, width, height, 0, 0, width, height));
        Assert.Equal(43, OcrPreprocess.ToGrayscale(bgra, width, height, OcrGrayMode.MinChannel)[50 * width + 50]);
        Assert.Equal(192, OcrPreprocess.ToGrayscale(bgra, width, height, OcrGrayMode.MaxChannel)[50 * width + 50]);

        // An amber button on a white page is a normal coloured block, not low-contrast ink.
        var light = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            light[i * 4] = 255; light[i * 4 + 1] = 255; light[i * 4 + 2] = 255; light[i * 4 + 3] = 255;
        }
        for (int y = 60; y < 95; y++)
            for (int x = 20; x < 120; x++)
            {
                int p = (y * width + x) * 4;
                light[p] = 92; light[p + 1] = 178; light[p + 2] = 232;
            }
        Assert.False(OcrPreprocess.HasLowLumaColor(light, width, height, 0, 0, width, height));
    }

    [Fact]
    public void ProbeSelectionUsesConfidenceGateAndScriptEvidence()
    {
        // Pure Persian page: the English probe has garbage text and low confidence (43), so it must
        // not join; running en+fa made the Latin model misread Persian digits and words.
        OcrScript persian = OcrCandidateScorer.SelectProbeScripts(new[]
        {
            (OcrScript.Arabic, 155.0, 82.0, "سلام فایل امروز آماده شد؟ بله تا ساعت"),
            (OcrScript.Latin, 141.0, 43.0, "Sa ola jool old olan gibi Juul cuclus b aly"),
            (OcrScript.Cyrillic, 103.0, 27.0, "ой заре Ду Мм Зеее Лао")
        });
        Assert.Equal(OcrScript.Arabic, persian);

        // English page: the fa probe garbage (conf 28) is dropped.
        OcrScript english = OcrCandidateScorer.SelectProbeScripts(new[]
        {
            (OcrScript.Latin, 501.0, 91.0, "The label on the blue button reads and the report lists 12 items"),
            (OcrScript.Arabic, 213.0, 28.0, "۵۰ ۱۲ ۹۱۵زا ۲۵00۲ 1۳6 300 ع1اط")
        });
        Assert.Equal(OcrScript.Latin, english);

        // Mixed Persian page with a URL: the low-confidence en probe carries structural evidence.
        OcrScript mixedUrl = OcrCandidateScorer.SelectProbeScripts(new[]
        {
            (OcrScript.Arabic, 437.0, 81.0, "راهنمای کار با مدل‌ها برای کار با مدل‌های زبانی"),
            (OcrScript.Latin, 463.0, 29.0, "se b 1S leis V/Ase dna anil Guinn hIPS://example.com/dOCs OpenAl Gemini")
        });
        Assert.Equal(OcrScript.Arabic | OcrScript.Latin, mixedUrl);

        // English page quoting a Persian phrase: the low-confidence fa probe shows a real Persian word.
        OcrScript mixedQuote = OcrCandidateScorer.SelectProbeScripts(new[]
        {
            (OcrScript.Latin, 501.0, 91.0, "The label on the blue button reads and the report lists 12 items"),
            (OcrScript.Arabic, 213.0, 28.0, "5۰ 12 915زا 300 \"سلام دنیا\" 25505 0110۳")
        });
        Assert.Equal(OcrScript.Arabic | OcrScript.Latin, mixedQuote);

        // Keyboard shortcut labels are Latin evidence on an otherwise Persian settings page.
        OcrScript shortcuts = OcrCandidateScorer.SelectProbeScripts(new[]
        {
            (OcrScript.Arabic, 205.0, 67.0, "شروع/توقف تبدیل خودکار میانبر استخراج متن از تصویر"),
            (OcrScript.Latin, 166.0, 31.0, "Ctrl+AltsT S395 Jaa Ctrl+Alt+O 229005 jl")
        });
        Assert.Equal(OcrScript.Arabic | OcrScript.Latin, shortcuts);

        // Garbage digit noise with no structural evidence stays out even with a higher raw score.
        OcrScript numbers = OcrCandidateScorer.SelectProbeScripts(new[]
        {
            (OcrScript.Arabic, 114.0, 79.0, "کد پیگیری شماره کارت نسخه قیمت"),
            (OcrScript.Latin, 133.0, 37.0, "52 35 EQS Gell FIVA SIoF 11S 3)lads Ae aus logs IVD")
        });
        Assert.Equal(OcrScript.Arabic, numbers);

        // A credible Cyrillic/Han probe is not blocked by a non-credible Arabic/Latin probe with a
        // higher raw score, and the fallback also prefers the credible probe.
        OcrScript han = OcrCandidateScorer.SelectProbeScripts(new[]
        {
            (OcrScript.Han, 60.0, 90.0, "你好世界"),
            (OcrScript.Latin, 100.0, 40.0, "garbage")
        });
        Assert.Equal(OcrScript.Han, han);
        OcrScript credibleFallback = OcrCandidateScorer.SelectProbeScripts(new[]
        {
            (OcrScript.Latin, 90.0, 40.0, "x"),
            (OcrScript.Arabic, 10.0, 60.0, "y")
        });
        Assert.Equal(OcrScript.Arabic, credibleFallback);

        Assert.True(OcrCandidateScorer.HasScriptEvidence(OcrScript.Latin, "https://example.com/help"));
        Assert.True(OcrCandidateScorer.HasScriptEvidence(OcrScript.Latin, "support@example.com"));
        Assert.False(OcrCandidateScorer.HasScriptEvidence(OcrScript.Latin, "we se Ubesd LBS Oldie Giyl3S"));
        Assert.False(OcrCandidateScorer.HasScriptEvidence(OcrScript.Arabic, "5۰ 12 915زا 300 25505 0110۳"));
        Assert.True(OcrCandidateScorer.HasScriptEvidence(OcrScript.Arabic, "امروز،"));
        Assert.True(OcrCandidateScorer.HasScriptEvidence(OcrScript.Arabic, "امروز؟"));
    }

    [Fact]
    public void PolarityNormalizeLiftsLightTextOnLightPanels()
    {
        const int width = 200, height = 100;
        var gray = new byte[width * height];
        Array.Fill(gray, (byte)248);
        // A pale blue panel (200) with white text dots (255): light text on a light background.
        for (int y = 30; y < 80; y++)
            for (int x = 30; x < 170; x++)
                gray[y * width + x] = 200;
        for (int y = 48; y < 62; y++)
            for (int x = 40; x < 160; x += 4)
                gray[y * width + x] = 255;
        Assert.True(OcrPreprocess.HasInvertedRegions(gray, width, height, 0, 0, width, height));
        byte[] normalized = OcrPreprocess.NormalizeBackground(
            OcrPreprocess.PolarityNormalize(gray, width, height, 0, 0, width, height, out bool changed), width, height);
        Assert.True(changed);
        Assert.True(normalized[50 * width + 40] < 80);      // white text dot became dark
        Assert.True(normalized[35 * width + 100] > 200);    // panel background became light
        Assert.True(normalized[5 * width + 5] > 200);       // page stays light

        // A near-white panel (232) still counts: the bright-ink margin must shrink near white
        // instead of exceeding 255 and never counting the ink.
        var pale = new byte[width * height];
        Array.Fill(pale, (byte)248);
        for (int y = 30; y < 80; y++)
            for (int x = 30; x < 170; x++)
                pale[y * width + x] = 232;
        for (int y = 48; y < 62; y++)
            for (int x = 40; x < 160; x += 4)
                pale[y * width + x] = 255;
        Assert.True(OcrPreprocess.HasInvertedRegions(pale, width, height, 0, 0, width, height));
        byte[] paleNormalized = OcrPreprocess.NormalizeBackground(
            OcrPreprocess.PolarityNormalize(pale, width, height, 0, 0, width, height, out bool paleChanged), width, height);
        Assert.True(paleChanged);
        Assert.True(paleNormalized[50 * width + 40] < 80);
        Assert.True(paleNormalized[35 * width + 100] > 200);
    }
}
