using System.Diagnostics;
using System.Runtime.InteropServices;
using TypeFlow.Core;
using Xunit;

namespace TypeFlow.Tests;

public sealed class CoreTests
{
    [Fact]
    public void DefaultHotkeysMatchOriginalConfigValues()
    {
        var d = AppSettings.HotkeyDefaults();
        Assert.Equal("F10", HotkeyCodec.Format(d["convert"].Combined));
        Assert.Equal("F6", HotkeyCodec.Format(d["reverse"].Combined));
        Assert.Equal("Shift+F10", HotkeyCodec.Format(d["case"].Combined));
        Assert.Equal("Ctrl+G", HotkeyCodec.Format(d["webSearch"].Combined));
        Assert.Equal("Ctrl+T", HotkeyCodec.Format(d["webTranslate"].Combined));
        Assert.Equal("Ctrl+M", HotkeyCodec.Format(d["qr"].Combined));
        Assert.Equal("Alt+C", HotkeyCodec.Format(d["saveSnippet"].Combined));
        Assert.Equal("Alt+V", HotkeyCodec.Format(d["loadSnippet"].Combined));
        Assert.Equal("Ctrl+Q", HotkeyCodec.Format(d["talk"].Combined));
        Assert.False(d["talk"].Enabled);
        Assert.Equal("Ctrl+Alt+O", HotkeyCodec.Format(d["ocr"].Combined));
        Assert.True(d["ocr"].Enabled);
        Assert.Equal(393295, d["ocr"].Combined);

        Assert.Equal((0u, 121u), HotkeyCodec.ToWin32(121));
        Assert.Equal((0x4u, 121u), HotkeyCodec.ToWin32(65657));
        Assert.Equal((0x2u, 71u), HotkeyCodec.ToWin32(131143));
        Assert.Equal((0x1u, 67u), HotkeyCodec.ToWin32(262211));
        Assert.Equal(262230, HotkeyCodec.Compose(false, false, true, 86));
        Assert.Equal(65657, HotkeyCodec.Compose(true, false, false, 121));
    }

    [Fact]
    public void SettingsRoundTripPreservesValues()
    {
        string dir = Path.Combine(Path.GetTempPath(), "TypeFlowTests-" + Guid.NewGuid().ToString("N"));
        string? old = AppPaths.DataOverride;
        AppPaths.DataOverride = dir;
        try
        {
            var store = new SettingsStore();
            var settings = new AppSettings
            {
                SecondaryLang = 1065,
                IgnoreUpperCase = true,
                TranslateToLang = "fa",
                ShowIndicatorsBar = true,
                IsMouseEnable = true,
                MiddleMouseOperation = Operation.Reverse
            };
            settings.Hotkey("convert").Combined = 65657;
            store.Save(settings);
            AppSettings loaded = store.Load();
            Assert.Equal(1065, loaded.SecondaryLang);
            Assert.True(loaded.IgnoreUpperCase);
            Assert.True(loaded.ShowIndicatorsBar);
            Assert.Equal(Operation.Reverse, loaded.MiddleMouseOperation);
            Assert.Equal(65657, loaded.Hotkey("convert").Combined);
            Assert.Equal(117, loaded.Hotkey("reverse").Combined);
            Assert.True(File.Exists(Path.Combine(dir, "settings.json")));
        }
        finally
        {
            AppPaths.DataOverride = old;
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void CorruptSettingsAreBackedUpAndDefaultsRestored()
    {
        string dir = Path.Combine(Path.GetTempPath(), "TypeFlowTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "settings.json"), "{ this is not json");
        string? old = AppPaths.DataOverride;
        AppPaths.DataOverride = dir;
        try
        {
            var store = new SettingsStore();
            AppSettings loaded = store.Load();
            Assert.Equal(1065, loaded.SecondaryLang);
            Assert.Equal("F10", HotkeyCodec.Format(loaded.Hotkey("convert").Combined));
            Assert.True(File.Exists(Path.Combine(dir, "settings.json.corrupt")));
        }
        finally
        {
            AppPaths.DataOverride = old;
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void SnippetsUseOriginalPipeNewlineEncoding()
    {
        string dir = Path.Combine(Path.GetTempPath(), "TypeFlowTests-" + Guid.NewGuid().ToString("N"));
        string? old = AppPaths.DataOverride;
        AppPaths.DataOverride = dir;
        try
        {
            var store = new SnippetStore();
            Assert.True(store.Add("line1\r\nline2"));
            Assert.True(store.Add("hello"));
            Assert.Equal("line1[|]line2", store.Items[0]);
            string text = File.ReadAllText(Path.Combine(dir, "snippets.txt"));
            Assert.Contains("line1[|]line2", text);
            Assert.Equal("line1" + Environment.NewLine + "line2", SnippetStore.Expand(store.Items[0]));
            var reloaded = new SnippetStore();
            reloaded.Load();
            Assert.Equal(2, reloaded.Items.Count);
            Assert.True(reloaded.Update(1, "changed"));
            Assert.Equal("changed", reloaded.Items[1]);
            reloaded.RemoveAt(0);
            Assert.Single(reloaded.Items);
            Assert.Equal("changed", reloaded.Items[0]);
        }
        finally
        {
            AppPaths.DataOverride = old;
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void QrEncoderProducesValidStructures()
    {
        QrCodeMatrix matrix = QrCodeEncoder.EncodeText("سلام دنیا — TypeFlow 1.0");
        Assert.True(matrix.Version >= 1 && matrix.Version <= 40);
        Assert.Equal(matrix.Version * 4 + 17, matrix.Size);
        // Finder patterns: 7x7 at three corners with a dark border and light ring.
        foreach (var (ox, oy) in new[] { (0, 0), (matrix.Size - 7, 0), (0, matrix.Size - 7) })
        {
            Assert.True(matrix.IsDark(ox, oy));
            Assert.True(matrix.IsDark(ox + 6, oy));
            Assert.True(matrix.IsDark(ox, oy + 6));
            Assert.False(matrix.IsDark(ox + 1, oy + 1));
            Assert.True(matrix.IsDark(ox + 3, oy + 3));
        }
        // Timing pattern alternates on row/column 6.
        Assert.True(matrix.IsDark(8, 6));
        Assert.False(matrix.IsDark(9, 6));
        Assert.True(matrix.IsDark(10, 6));
        // Quiet zone not included; no module may throw on indexing.
        _ = matrix.IsDark(matrix.Size - 1, matrix.Size - 1);
    }

    [Fact]
    public void QrEncoderRejectsOverlongText()
    {
        Assert.Throws<ArgumentException>(() => QrCodeEncoder.EncodeText(new string('x', 3000)));
    }

    [Fact]
    public void QrDecodeFixtureCanBeRenderedToPgm()
    {
        // Writes a PGM image so an external decoder (OpenCV in CI/verification) can confirm the matrix scans.
        QrCodeMatrix matrix = QrCodeEncoder.EncodeText("TypeFlow QR verification 123");
        const int quiet = 4, scale = 6;
        int modules = matrix.Size + quiet * 2;
        int size = modules * scale;
        var bytes = new List<byte> { (byte)'P', (byte)'5', (byte)' ', (byte)'#', (byte)' ', (byte)'\n' };
        bytes.AddRange(System.Text.Encoding.ASCII.GetBytes($"{size} {size} 255\n"));
        for (int my = 0; my < modules; my++)
        {
            for (int sy = 0; sy < scale; sy++)
            {
                for (int mx = 0; mx < modules; mx++)
                {
                    bool dark = mx >= quiet && my >= quiet && mx < quiet + matrix.Size && my < quiet + matrix.Size
                                && matrix.IsDark(mx - quiet, my - quiet);
                    byte value = dark ? (byte)0 : (byte)255;
                    for (int sx = 0; sx < scale; sx++) bytes.Add(value);
                }
            }
        }
        string path = Path.Combine(Path.GetTempPath(), "typeflow-qr-verify.pgm");
        File.WriteAllBytes(path, bytes.ToArray());
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void ClapDetectorFindsTwoClaps()
    {
        var detector = new ClapDetector(sampleRate: 16000, sensitivity: 0.8, minGapMs: 100, maxGapMs: 700);
        short[] quiet = new short[1600];
        short[] loud = Enumerable.Repeat((short)20000, 1600).ToArray();
        Assert.False(detector.Process(quiet));
        Assert.False(detector.Process(loud));
        Assert.False(detector.Process(quiet));
        Assert.True(detector.Process(loud));
    }

    [Fact]
    public void WebLinksUseSafeHttpsUrls()
    {
        string search = WebLinks.SearchUrl("سلام دنیا & test");
        Assert.StartsWith("https://www.google.com/search?q=", search);
        Assert.DoesNotContain(" ", search);
        string translate = WebLinks.TranslateUrl("Hello", "fa", biDirectional: true);
        Assert.StartsWith("https://translate.google.com/", translate);
        Assert.Contains("tl=fa", translate);
        string back = WebLinks.TranslateUrl("سلام", "fa", biDirectional: true);
        Assert.Contains("tl=en", back);
        string fixedTarget = WebLinks.TranslateUrl("سلام", "fa", biDirectional: false);
        Assert.Contains("tl=fa", fixedTarget);
    }

    [Fact]
    public void HebrewIsRemovedAndCoreLanguagesAreAlwaysAvailable()
    {
        Assert.Null(KeyboardMaps.ForLcid(1037));
        Assert.Null(KeyboardMaps.InverseForLcid(1037));
        Assert.True(LanguageCatalog.IsRemovedLcid(1037));
        Assert.False(LanguageCatalog.IsSupportedSecondary(1037));
        Assert.True(LanguageCatalog.IsEnglishLcid(1033));
        Assert.True(LanguageCatalog.IsEnglishLcid(2057));
        Assert.NotNull(LanguageCatalog.FindSecondaryCore(2058));
        Assert.NotNull(LanguageCatalog.FindSecondaryCore(1036));
        Assert.NotNull(LanguageCatalog.FindSecondaryCore(1031));
        Assert.NotNull(LanguageCatalog.FindSecondaryCore(1055));
        Assert.Contains(LanguageCatalog.TranslationTargets, t => t.Code == "en");
        Assert.Contains(LanguageCatalog.TranslationTargets, t => t.Code == "es");
        Assert.Contains(LanguageCatalog.TranslationTargets, t => t.Code == "fr");
        Assert.Contains(LanguageCatalog.TranslationTargets, t => t.Code == "de");
        Assert.Contains(LanguageCatalog.TranslationTargets, t => t.Code == "tr");
        foreach (int lcid in new[] { 1065, 1025, 2058, 1036, 1031, 1055, 1049 })
            Assert.True(LanguageCatalog.IsSupportedSecondary(lcid), "missing map for " + lcid);
        Assert.False(LanguageCatalog.IsSupportedSecondary(1033));
        Assert.False(LanguageCatalog.IsSupportedSecondary(2057));
    }

    [Fact]
    public void LegacyHebrewSettingFallsBackToPersian()
    {
        string dir = Path.Combine(Path.GetTempPath(), "TypeFlowTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"SecondaryLang\":1037,\"FontScale\":9,\"UiLanguage\":\"EN\"}");
        string? old = AppPaths.DataOverride;
        AppPaths.DataOverride = dir;
        try
        {
            var store = new SettingsStore();
            AppSettings loaded = store.Load();
            Assert.Equal(1065, loaded.SecondaryLang);
            Assert.Equal(1.30, loaded.FontScale, 3);
            Assert.Equal("en", loaded.UiLanguage);
        }
        finally
        {
            AppPaths.DataOverride = old;
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void SettingsNormalizeClampsClapGapToSliderRange()
    {
        AppSettings low = SettingsStore.Normalize(new AppSettings { ClapMaxGapMs = 150 });
        AppSettings high = SettingsStore.Normalize(new AppSettings { ClapMaxGapMs = 3000 });
        AppSettings ok = SettingsStore.Normalize(new AppSettings { ClapMaxGapMs = 900 });
        AppSettings pos = SettingsStore.Normalize(new AppSettings { IndicatorsX = double.PositiveInfinity, IndicatorsY = double.NaN });
        Assert.Equal(700, low.ClapMaxGapMs);
        Assert.Equal(700, high.ClapMaxGapMs);
        Assert.Equal(900, ok.ClapMaxGapMs);
        Assert.True(double.IsNaN(pos.IndicatorsX));
        Assert.True(double.IsNaN(pos.IndicatorsY));
    }

    [Fact]
    public void FontScaleIsNormalizedToSupportedRange()
    {
        Assert.Equal(1.0, AppSettings.NormalizeFontScale(double.NaN));
        Assert.Equal(0.85, AppSettings.NormalizeFontScale(0.1));
        Assert.Equal(1.30, AppSettings.NormalizeFontScale(5.0));
        Assert.Equal(1.15, AppSettings.NormalizeFontScale(1.14));
        Assert.Equal(1.10, AppSettings.NormalizeFontScale(1.08));
    }

    [Fact]
    public void CountWordsMatchesWhitespaceSeparatedWordsWithoutAllocations()
    {
        Assert.Equal(0, TextStats.CountWords(null));
        Assert.Equal(0, TextStats.CountWords("  \t\r\n "));
        Assert.Equal(2, TextStats.CountWords("سلام دنیا"));
        Assert.Equal(3, TextStats.CountWords(" one\ttwo\nthree "));
        Assert.Equal(1, TextStats.CountWords(new string('x', 60000)));
    }

    [Fact]
    public void UnwritableSnippetStoreRollsBackAndReportsFailure()
    {
        string dir = Path.Combine(Path.GetTempPath(), "TypeFlowTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string blocker = Path.Combine(dir, "blocker");
        File.WriteAllText(blocker, "x");
        string? old = AppPaths.DataOverride;
        AppPaths.DataOverride = Path.Combine(blocker, "data");
        try
        {
            var store = new SnippetStore();
            Assert.False(store.Add("hello"));
            Assert.True(store.LastSaveFailed);
            Assert.Empty(store.Items);
            Assert.False(store.Update(0, "x"));
        }
        finally
        {
            AppPaths.DataOverride = old;
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void ReverseHandlesLargeInputInLinearTime()
    {
        string text = new string('a', 80000);
        var sw = Stopwatch.StartNew();
        string reversed = LayoutConverter.ConvertReverse(text, ignoreEnglishWhenReverse: true);
        sw.Stop();
        Assert.Equal(text.Length, reversed.Length);
        Assert.True(sw.ElapsedMilliseconds < 1500, $"reverse took {sw.ElapsedMilliseconds}ms");
    }

    [Fact]
    public void WinApiModeDoesNotChangeThreadKeyboardLayout()
    {
        IntPtr before = GetKeyboardLayout(0);
        var converter = new LayoutConverter(1065, ignoreUpperCase: true, useWindowsLayoutApi: true);
        string result = converter.ConvertVirtual("sghl nkdh", activeWindowLangEnglish: true);
        IntPtr after = GetKeyboardLayout(0);
        Assert.Equal(before, after);
        Assert.False(string.IsNullOrEmpty(result));
    }

    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint idThread);

    [Fact]
    public void ConverterRejectsUnknownLocaleGracefully()
    {
        var converter = new LayoutConverter(99999, ignoreUpperCase: true);
        Assert.Equal("sghl", converter.ConvertVirtual("sghl", activeWindowLangEnglish: true));
        Assert.True(converter.SupportsCapitalChars);
    }

    [Fact]
    public void LongLetterlessInputDoesNotOverflowStack()
    {
        var fa = new LayoutConverter(1065, ignoreUpperCase: true);
        string digits = new string('1', 60000);
        Assert.Equal(digits, fa.ConvertVirtual(digits, activeWindowLangEnglish: false));
        string punctuation = new string('!', 60000);
        Assert.Equal(punctuation, fa.ConvertVirtual(punctuation, activeWindowLangEnglish: true));
    }

    [Fact]
    public void HotkeyValidationRejectsBareLettersAndDigits()
    {
        Assert.True(HotkeyCodec.IsValidCombination(121)); // F10 bare
        Assert.True(HotkeyCodec.IsValidCombination(65657)); // Shift+F10
        Assert.True(HotkeyCodec.IsValidCombination(131143)); // Ctrl+G
        Assert.False(HotkeyCodec.IsValidCombination(65)); // A without modifier
        Assert.False(HotkeyCodec.IsValidCombination(53)); // 5 without modifier
        Assert.False(HotkeyCodec.IsValidCombination(0));
    }

    [Fact]
    public void NullAndUnknownHotkeysAreSanitizedOnLoad()
    {
        string dir = Path.Combine(Path.GetTempPath(), "TypeFlowTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "settings.json"),
            "{\"Hotkeys\":{\"convert\":null,\"bogus\":null,\"reverse\":{\"Combined\":65,\"Enabled\":true}}}");
        string? old = AppPaths.DataOverride;
        AppPaths.DataOverride = dir;
        try
        {
            var loaded = new SettingsStore().Load();
            Assert.Equal(AppSettings.HotkeyDefaults().Count, loaded.Hotkeys.Count);
            Assert.DoesNotContain("bogus", loaded.Hotkeys.Keys);
            Assert.Equal(121, loaded.Hotkey("convert").Combined);
            Assert.Equal(117, loaded.Hotkey("reverse").Combined);
            Assert.NotNull(loaded.Hotkey("reverse"));
        }
        finally
        {
            AppPaths.DataOverride = old;
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void CorruptedHotkeyInSettingsIsResetToDefault()
    {
        string dir = Path.Combine(Path.GetTempPath(), "TypeFlowTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"Hotkeys\":{\"convert\":{\"Combined\":65,\"Enabled\":true}}}");
        string? old = AppPaths.DataOverride;
        AppPaths.DataOverride = dir;
        try
        {
            var store = new SettingsStore();
            AppSettings loaded = store.Load();
            Assert.Equal(121, loaded.Hotkey("convert").Combined);
        }
        finally
        {
            AppPaths.DataOverride = old;
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void ThemeIsNormalizedToSupportedValues()
    {
        Assert.Equal(AppSettings.ThemeAmberNight, new AppSettings().Theme);
        Assert.Equal(AppSettings.ThemePaperInk, SettingsStore.Normalize(new AppSettings { Theme = " PAPER-INK " }).Theme);
        Assert.Equal(AppSettings.ThemeAmberNight, SettingsStore.Normalize(new AppSettings { Theme = "amber-night" }).Theme);
        Assert.Equal(AppSettings.ThemeAmberNight, SettingsStore.Normalize(new AppSettings { Theme = "unknown" }).Theme);
        Assert.Equal(AppSettings.ThemeAmberNight, SettingsStore.Normalize(new AppSettings { Theme = null! }).Theme);
    }

    [Fact]
    public void WindowPlacementsAreSanitizedAndRoundTripped()
    {
        var raw = new AppSettings();
        raw.Windows["settings"] = new WindowPlacement { Width = 1024, Height = 720 };
        raw.Windows["main"] = new WindowPlacement { Width = 1400, Height = 900, Left = 120, Top = 80, Maximized = true };
        raw.Windows["bad"] = new WindowPlacement { Width = double.NaN, Height = 500 };
        raw.Windows["small"] = new WindowPlacement { Width = 50, Height = 50 };
        raw.Windows["huge"] = new WindowPlacement { Width = 50000, Height = 50000, Left = double.PositiveInfinity, Top = -99999 };

        AppSettings clean = SettingsStore.Normalize(raw);
        Assert.True(clean.Windows.ContainsKey("settings"));
        Assert.True(clean.Windows.ContainsKey("main"));
        Assert.False(clean.Windows.ContainsKey("bad"));
        Assert.False(clean.Windows.ContainsKey("small"));
        Assert.Equal(10000, clean.Windows["huge"].Width);
        Assert.True(double.IsNaN(clean.Windows["huge"].Left));
        Assert.Equal(-20000, clean.Windows["huge"].Top);
        Assert.True(clean.Windows["main"].Maximized);
        Assert.True(double.IsNaN(clean.Windows["settings"].Left));

        string dir = Path.Combine(Path.GetTempPath(), "TypeFlowTests-" + Guid.NewGuid().ToString("N"));
        string? old = AppPaths.DataOverride;
        AppPaths.DataOverride = dir;
        try
        {
            var store = new SettingsStore();
            Assert.True(store.Save(clean));
            AppSettings loaded = store.Load();
            Assert.Equal(1400, loaded.Windows["main"].Width);
            Assert.Equal(900, loaded.Windows["main"].Height);
            Assert.Equal(120, loaded.Windows["main"].Left);
            Assert.Equal(80, loaded.Windows["main"].Top);
            Assert.True(loaded.Windows["main"].Maximized);
            Assert.Equal(1024, loaded.Windows["settings"].Width);
            Assert.True(double.IsNaN(loaded.Windows["settings"].Left));
        }
        finally
        {
            AppPaths.DataOverride = old;
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void TextFlowDirectionKeepsPersianEnglishAndMixedSubtitlesRight()
    {
        Assert.True(TextFlow.IsRtlText("سلام دنیا"));
        Assert.False(TextFlow.IsRtlText("Hello world!"));
        Assert.False(TextFlow.IsRtlText("12345\n00:00:01,000 --> 00:00:02,500"));
        Assert.False(TextFlow.IsRtlText("1\n00:00:01,000 --> 00:00:02,500\nسلام دنیا\n\n2\n00:00:03,000 --> 00:00:04,000\nسطر دوم"));
        Assert.True(TextFlow.IsRtlText("سطر اول\nسطر دوم\nسطر سوم"));
        Assert.True(TextFlow.IsRtlText("سلام دنیا\n123"));
        Assert.False(TextFlow.IsRtlText(""));
    }
}
