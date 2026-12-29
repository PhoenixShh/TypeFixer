using System.Globalization;

namespace TypeFlow.Core;

/// <summary>A selectable language with stable LCID/code and localized labels.</summary>
public sealed record LanguageOption(int Lcid, string Code, string NativeName, string PersianName, string EnglishName)
{
    public string DisplayName(string uiLanguage) =>
        uiLanguage.Equals("en", StringComparison.OrdinalIgnoreCase) ? EnglishName : PersianName;
}

/// <summary>
/// Single source of truth for languages TypeFlow offers. Core secondary languages are always
/// available even when Windows has no matching input layout installed.
/// </summary>
public static class LanguageCatalog
{
    public const int EnglishLcid = 1033;
    public const int DefaultSecondaryLcid = 1065;

    private static readonly HashSet<int> RemovedLcids = new() { 1037 };

    public static IReadOnlyList<LanguageOption> SecondaryCore { get; } = new[]
    {
        new LanguageOption(1065, "fa", "فارسی", "فارسی (ایران)", "Persian (Iran)"),
        new LanguageOption(1025, "ar", "العربية", "عربی", "Arabic"),
        new LanguageOption(2058, "es", "Español", "اسپانیایی (آمریکای لاتین)", "Spanish (Latin America)"),
        new LanguageOption(1036, "fr", "Français", "فرانسوی", "French"),
        new LanguageOption(1031, "de", "Deutsch", "آلمانی", "German"),
        new LanguageOption(1055, "tr", "Türkçe", "ترکی", "Turkish"),
        new LanguageOption(1049, "ru", "Русский", "روسی", "Russian")
    };

    public static IReadOnlyList<LanguageOption> TranslationTargets { get; } = new[]
    {
        new LanguageOption(0, "fa", "فارسی", "فارسی", "Persian"),
        new LanguageOption(0, "en", "English", "انگلیسی", "English"),
        new LanguageOption(0, "ar", "العربية", "عربی", "Arabic"),
        new LanguageOption(0, "ru", "Русский", "روسی", "Russian"),
        new LanguageOption(0, "de", "Deutsch", "آلمانی", "German"),
        new LanguageOption(0, "fr", "Français", "فرانسوی", "French"),
        new LanguageOption(0, "es", "Español", "اسپانیایی", "Spanish"),
        new LanguageOption(0, "tr", "Türkçe", "ترکی", "Turkish"),
        new LanguageOption(0, "zh", "中文", "چینی", "Chinese")
    };

    public static bool IsRemovedLcid(int lcid) => RemovedLcids.Contains(lcid);

    public static bool IsEnglishLcid(int lcid)
    {
        if (lcid == EnglishLcid) return true;
        if (lcid <= 0) return false;
        try
        {
            return CultureInfo.GetCultureInfo(lcid).TwoLetterISOLanguageName
                .Equals("en", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static LanguageOption? FindSecondaryCore(int lcid)
    {
        foreach (LanguageOption option in SecondaryCore)
            if (option.Lcid == lcid) return option;
        return null;
    }

    public static LanguageOption? FindTranslationTarget(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        foreach (LanguageOption option in TranslationTargets)
            if (option.Code.Equals(code.Trim(), StringComparison.OrdinalIgnoreCase)) return option;
        return null;
    }

    /// <summary>True when a saved secondary language can be converted (map exists and is not removed/English).</summary>
    public static bool IsSupportedSecondary(int lcid)
    {
        if (lcid <= 0 || IsEnglishLcid(lcid) || IsRemovedLcid(lcid)) return false;
        return KeyboardMaps.ForLcid(lcid) is not null;
    }

    public static string SecondaryDisplayName(int lcid, string uiLanguage)
    {
        LanguageOption? core = FindSecondaryCore(lcid);
        if (core is not null) return core.DisplayName(uiLanguage);
        try
        {
            CultureInfo culture = CultureInfo.GetCultureInfo(lcid);
            return uiLanguage.Equals("en", StringComparison.OrdinalIgnoreCase)
                ? culture.EnglishName
                : culture.NativeName;
        }
        catch
        {
            return lcid.ToString(CultureInfo.InvariantCulture);
        }
    }

    public static string TranslationDisplayName(string? code, string uiLanguage)
    {
        LanguageOption? target = FindTranslationTarget(code);
        if (target is not null) return target.DisplayName(uiLanguage);
        return string.IsNullOrWhiteSpace(code) ? "fa" : code.Trim();
    }
}
