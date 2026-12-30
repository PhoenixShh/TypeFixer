using System.Globalization;
using System.Text.Json.Serialization;

namespace TypeFlow.Core;

/// <summary>Operations in the same order/values as the original <c>WorkKeyModeEnum</c>.</summary>
public enum Operation
{
    None = 0,
    ConvertLayout = 10,
    Reverse = 20,
    UpperLower = 30,
    WebSearch = 40,
    WebTranslate = 50,
    Talk = 60,
    QrCode = 70,
    SaveSnippet = 80,
    LoadSnippet = 90
}

public sealed class HotkeySetting
{
    public int Combined { get; set; }
    public bool Enabled { get; set; } = true;
}

/// <summary>Saved size (and optionally position/maximized state) of a resizable window.</summary>
public sealed class WindowPlacement
{
    public double Width { get; set; }
    public double Height { get; set; }
    public double Left { get; set; } = double.NaN;
    public double Top { get; set; } = double.NaN;
    public bool Maximized { get; set; }
}

/// <summary>User-defined OpenAI-compatible provider. The API key is stored separately with DPAPI.</summary>
public sealed class AiCustomProvider
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
}

public sealed class AppSettings
{
    public int SecondaryLang { get; set; } = 1065;
    public bool IgnoreUpperCase { get; set; } = true;
    public bool IgnoreEnglishWhenReverse { get; set; } = true;
    public bool IsMouseEnable { get; set; }
    public Operation MiddleMouseOperation { get; set; } = Operation.ConvertLayout;
    public bool IsClapsEnable { get; set; }
    public Operation ClapsOperation { get; set; } = Operation.ConvertLayout;
    public int ClapSensitivity { get; set; } = 55;
    public int ClapMaxGapMs { get; set; } = 700;
    public bool ShowSplash { get; set; } = true;
    public bool SoundEnable { get; set; }
    public string SoundName { get; set; } = "sound3";
    public bool UseWindowsVirtualChars { get; set; }
    public bool ShowLanguageMarker { get; set; }
    public bool ShowIndicatorsBar { get; set; }
    public double IndicatorsX { get; set; } = double.NaN;
    public double IndicatorsY { get; set; } = double.NaN;
    public bool IsFirstTimeUsage { get; set; } = true;
    public bool RunAtStartup { get; set; }
    public bool ShowDesktopNotifications { get; set; }
    public bool ReverseSpecialMode { get; set; }
    public string TranslateToLang { get; set; } = "fa";
    public bool TranslateBiDirectional { get; set; } = true;
    public string UiLanguage { get; set; } = "fa";
    public string Theme { get; set; } = DefaultTheme;
    public double FontScale { get; set; } = 1.0;
    public bool AutoCheckUpdates { get; set; }
    public string OcrLanguage { get; set; } = OcrDefaultLanguage;
    public bool UseWindowsOcr { get; set; } = true;
    public bool SyncEnabled { get; set; }
    public bool SyncAuto { get; set; } = true;
    // Empty means "this build's default": the Google-account provider when a Firebase project is
    // configured, otherwise Gemini with a personal key (see AiProviders.NormalizeId).
    public string AiProvider { get; set; } = string.Empty;
    public string AiByokModel { get; set; } = "gemini-3.5-flash-lite";
    // Last model picked per provider (provider id -> model id); device-local like the API keys.
    public Dictionary<string, string> AiModels { get; set; } = new();
    // Custom providers and built-in providers the user removed from the list (device-local).
    public List<AiCustomProvider> AiCustomProviders { get; set; } = new();
    public List<string> AiHiddenProviders { get; set; } = new();
    public int AiConsentVersion { get; set; }
    public Dictionary<string, WindowPlacement> Windows { get; set; } = new();
    public Dictionary<string, HotkeySetting> Hotkeys { get; set; } = HotkeyDefaults();

    public const int CurrentAiConsentVersion = 2;
    public const double MinFontScale = 0.85;
    public const double MaxFontScale = 1.30;
    public const double FontScaleStep = 0.05;
    public const string ThemeAmberNight = "amber-night";
    public const string ThemePaperInk = "paper-ink";
    public const string DefaultTheme = ThemeAmberNight;
    public const string OcrDefaultLanguage = "fa";

    public static double NormalizeFontScale(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0) return 1.0;
        double clamped = Math.Clamp(value, MinFontScale, MaxFontScale);
        return Math.Round(clamped * 20.0, MidpointRounding.AwayFromZero) / 20.0;
    }

    public static Dictionary<string, HotkeySetting> HotkeyDefaults() => new()
    {
        ["convert"] = new HotkeySetting { Combined = 121, Enabled = true },
        ["reverse"] = new HotkeySetting { Combined = 117, Enabled = true },
        ["case"] = new HotkeySetting { Combined = 65657, Enabled = true },
        ["webSearch"] = new HotkeySetting { Combined = 131143, Enabled = true },
        ["webTranslate"] = new HotkeySetting { Combined = 131156, Enabled = true },
        ["qr"] = new HotkeySetting { Combined = 131149, Enabled = true },
        ["saveSnippet"] = new HotkeySetting { Combined = 262211, Enabled = true },
        ["loadSnippet"] = new HotkeySetting { Combined = 262230, Enabled = true },
        ["ocr"] = new HotkeySetting { Combined = 393295, Enabled = true },
        ["talk"] = new HotkeySetting { Combined = 131153, Enabled = false }
    };

    public HotkeySetting Hotkey(string key)
    {
        if (!Hotkeys.TryGetValue(key, out HotkeySetting? setting) || setting is null)
        {
            setting = new HotkeySetting { Combined = 0, Enabled = false };
            Hotkeys[key] = setting;
        }
        return setting;
    }
}

public static class HotkeyCodec
{
    public const int ModShift = 0x10000;
    public const int ModControl = 0x20000;
    public const int ModAlt = 0x40000;

    public static int KeyCode(int combined) => combined & 0xFFFF;

    public static int Compose(bool shift, bool control, bool alt, int keyCode) =>
        (shift ? ModShift : 0) | (control ? ModControl : 0) | (alt ? ModAlt : 0) | (keyCode & 0xFF);

    public static string Format(int combined)
    {
        if (combined == 0) return "—";
        string text = string.Empty;
        if ((combined & ModShift) != 0) text += "Shift+";
        if ((combined & ModControl) != 0) text += "Ctrl+";
        if ((combined & ModAlt) != 0) text += "Alt+";
        text += KeyName(KeyCode(combined));
        return text;
    }

    public static string KeyName(int vk)
    {
        if (vk >= 112 && vk <= 123) return "F" + (vk - 111).ToString(CultureInfo.InvariantCulture);
        if (vk >= 65 && vk <= 90) return ((char)vk).ToString();
        if (vk >= 48 && vk <= 57) return ((char)vk).ToString();
        if (vk >= 32 && vk < 127) return ((char)vk).ToString();
        return "VK" + vk.ToString(CultureInfo.InvariantCulture);
    }

    public static bool IsAllowedKey(int vk) =>
        (vk >= 112 && vk <= 123) || (vk >= 65 && vk <= 90) || (vk >= 48 && vk <= 57);

    /// <summary>
    /// F1..F12 may be used bare (the original defaults F10/F6); letters and digits require at least
    /// one modifier so a corrupted settings file cannot hijack ordinary typing.
    /// </summary>
    public static bool IsValidCombination(int combined)
    {
        int vk = KeyCode(combined);
        if (!IsAllowedKey(vk)) return false;
        if (vk >= 112 && vk <= 123) return true;
        return (combined & (ModShift | ModControl | ModAlt)) != 0;
    }

    public static (uint Modifiers, uint Vk) ToWin32(int combined)
    {
        uint mods = 0;
        if ((combined & ModAlt) != 0) mods |= 0x0001;
        if ((combined & ModControl) != 0) mods |= 0x0002;
        if ((combined & ModShift) != 0) mods |= 0x0004;
        return (mods, (uint)KeyCode(combined));
    }
}

public static class TextStats
{
    public static int CountWords(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int words = 0;
        bool inWord = false;
        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                inWord = false;
            }
            else if (!inWord)
            {
                words++;
                inWord = true;
            }
        }
        return words;
    }

    public static int CountChars(string? text) => text?.Length ?? 0;
}

public static class WebLinks
{
    public static string SearchUrl(string query) =>
        "https://www.google.com/search?q=" + Uri.EscapeDataString(query ?? string.Empty);

    public static string TranslateUrl(string text, string targetLanguage, bool biDirectional)
    {
        string target = TranslateTargetFor(text, targetLanguage, biDirectional);
        return "https://translate.google.com/?sl=auto&tl=" + Uri.EscapeDataString(target)
             + "&text=" + Uri.EscapeDataString(text ?? string.Empty) + "&op=translate";
    }

    /// <summary>
    /// Target language for a translation. In bi-directional mode Latin/English text translates into
    /// the configured target while any other script (e.g. Persian) translates into English.
    /// </summary>
    public static string TranslateTargetFor(string? text, string? targetLanguage, bool biDirectional)
    {
        string t = string.IsNullOrWhiteSpace(targetLanguage) ? "fa" : targetLanguage.Trim();
        if (!biDirectional || string.IsNullOrWhiteSpace(text)) return t;
        return IsMostlyEnglish(text) ? t : "en";
    }

    public static bool IsMostlyEnglish(string? text)
    {
        int english = 0, other = 0;
        foreach (char c in text ?? string.Empty)
        {
            if (c == ' ' || !char.IsLetter(c)) continue;
            if (LayoutConverter.IsEnglishChar(c)) english++;
            else other++;
        }
        return english > other;
    }
}

/// <summary>
/// Picks the paragraph direction of free text shown in a text box: a mostly RTL text stays RTL, while
/// neutral lines (numbers, timestamps) count half so that format lines in a mixed file (for example a
/// subtitle file with Persian cues) do not force RTL and visually reorder their number runs.
/// </summary>
public static class TextFlow
{
    public static bool IsRtlText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        int rtlLines = 0, ltrLines = 0, neutralLines = 0;
        int rtl = 0, latin = 0;
        bool hasChar = false;
        // Index-based scan (no per-line allocations): this runs on every TextChanged of the auto-direction boxes.
        for (int i = 0; i <= text.Length; i++)
        {
            char c = i < text.Length ? text[i] : '\n';
            if (c == '\n')
            {
                if (rtl > 0 && rtl >= latin) rtlLines++;
                else if (latin > 0) ltrLines++;
                else if (hasChar) neutralLines++;
                rtl = 0; latin = 0; hasChar = false;
                continue;
            }
            if (c == '\r') continue;
            if (!char.IsWhiteSpace(c)) hasChar = true;
            if (!char.IsLetter(c)) continue;
            if (IsRtlLetter(c)) rtl++; else latin++;
        }
        return rtlLines > ltrLines + neutralLines / 2.0;
    }

    private static bool IsRtlLetter(char c) =>
        (c >= '\u0590' && c <= '\u08FF') || (c >= '\uFB1D' && c <= '\uFDFF') || (c >= '\uFE70' && c <= '\uFEFF');
}

public sealed class SnippetItem
{
    public int Index { get; set; }
    public string Text { get; set; } = string.Empty;
}
