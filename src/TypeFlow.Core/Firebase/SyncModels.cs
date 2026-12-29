using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Encodings.Web;

namespace TypeFlow.Core;

public enum SyncError
{
    NotConfigured,
    AuthRequired,
    PassphraseRequired,
    InvalidPassphrase,
    CorruptData,
    PermissionDenied,
    Network,
    QuotaExceeded,
    PayloadTooLarge,
    ApplyFailed,
    ServerError,
    RollbackDetected
}

public sealed class SyncException : Exception
{
    public SyncError Code { get; }
    public SyncException(SyncError code, string message, Exception? inner = null) : base(message, inner) => Code = code;
}

/// <summary>
/// Explicit subset of settings that is safe to sync across devices. Device-local state
/// (window positions, auto-start, AI/BYOK/sync configuration) is intentionally excluded.
/// </summary>
public sealed class SyncableSettings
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
    public bool ReverseSpecialMode { get; set; }
    public string TranslateToLang { get; set; } = "fa";
    public bool TranslateBiDirectional { get; set; } = true;
    public string UiLanguage { get; set; } = "fa";
    public string Theme { get; set; } = AppSettings.DefaultTheme;
    public double FontScale { get; set; } = 1.0;
    public bool AutoCheckUpdates { get; set; }
    public string OcrLanguage { get; set; } = AppSettings.OcrDefaultLanguage;
    public bool UseWindowsOcr { get; set; } = true;
    public Dictionary<string, HotkeySetting> Hotkeys { get; set; } = AppSettings.HotkeyDefaults();

    public static SyncableSettings From(AppSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new SyncableSettings
        {
            SecondaryLang = s.SecondaryLang,
            IgnoreUpperCase = s.IgnoreUpperCase,
            IgnoreEnglishWhenReverse = s.IgnoreEnglishWhenReverse,
            IsMouseEnable = s.IsMouseEnable,
            MiddleMouseOperation = s.MiddleMouseOperation,
            IsClapsEnable = s.IsClapsEnable,
            ClapsOperation = s.ClapsOperation,
            ClapSensitivity = s.ClapSensitivity,
            ClapMaxGapMs = s.ClapMaxGapMs,
            ShowSplash = s.ShowSplash,
            SoundEnable = s.SoundEnable,
            SoundName = s.SoundName,
            UseWindowsVirtualChars = s.UseWindowsVirtualChars,
            ShowLanguageMarker = s.ShowLanguageMarker,
            ShowIndicatorsBar = s.ShowIndicatorsBar,
            ReverseSpecialMode = s.ReverseSpecialMode,
            TranslateToLang = s.TranslateToLang,
            TranslateBiDirectional = s.TranslateBiDirectional,
            UiLanguage = s.UiLanguage,
            Theme = s.Theme,
            FontScale = s.FontScale,
            AutoCheckUpdates = s.AutoCheckUpdates,
            OcrLanguage = s.OcrLanguage,
            UseWindowsOcr = s.UseWindowsOcr,
            Hotkeys = CloneHotkeys(s.Hotkeys)
        };
    }

    public void ApplyTo(AppSettings target)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.SecondaryLang = SecondaryLang;
        target.IgnoreUpperCase = IgnoreUpperCase;
        target.IgnoreEnglishWhenReverse = IgnoreEnglishWhenReverse;
        target.IsMouseEnable = IsMouseEnable;
        target.MiddleMouseOperation = MiddleMouseOperation;
        target.IsClapsEnable = IsClapsEnable;
        target.ClapsOperation = ClapsOperation;
        target.ClapSensitivity = ClapSensitivity;
        target.ClapMaxGapMs = ClapMaxGapMs;
        target.ShowSplash = ShowSplash;
        target.SoundEnable = SoundEnable;
        target.SoundName = SoundName;
        target.UseWindowsVirtualChars = UseWindowsVirtualChars;
        target.ShowLanguageMarker = ShowLanguageMarker;
        target.ShowIndicatorsBar = ShowIndicatorsBar;
        target.ReverseSpecialMode = ReverseSpecialMode;
        target.TranslateToLang = TranslateToLang;
        target.TranslateBiDirectional = TranslateBiDirectional;
        target.UiLanguage = UiLanguage;
        target.Theme = Theme;
        target.FontScale = FontScale;
        target.AutoCheckUpdates = AutoCheckUpdates;
        target.OcrLanguage = OcrLanguage;
        target.UseWindowsOcr = UseWindowsOcr;
        target.Hotkeys = CloneHotkeys(Hotkeys);
    }

    public static Dictionary<string, HotkeySetting> CloneHotkeys(IReadOnlyDictionary<string, HotkeySetting>? source)
    {
        var result = new Dictionary<string, HotkeySetting>(StringComparer.Ordinal);
        if (source is null) return result;
        foreach (KeyValuePair<string, HotkeySetting> pair in source)
        {
            if (pair.Value is null) continue;
            result[pair.Key] = new HotkeySetting { Combined = pair.Value.Combined, Enabled = pair.Value.Enabled };
        }
        return result;
    }
}

public sealed class SyncPayload
{
    public SyncableSettings Settings { get; set; } = new();
    public List<string> Snippets { get; set; } = new();
    public string UpdatedAtUtc { get; set; } = string.Empty;
    public string DeviceId { get; set; } = string.Empty;
}

/// <summary>Unencrypted metadata stored alongside the encrypted blob in Firestore.</summary>
public sealed class SyncEnvelope
{
    public string Format { get; set; } = SyncCrypto.FormatId;
    public int Version { get; set; } = SyncCrypto.Version;
    public int Revision { get; set; }
    public string Kdf { get; set; } = SyncCrypto.KdfName;
    public int Iterations { get; set; } = SyncCrypto.DefaultIterations;
    public string Salt { get; set; } = string.Empty;
    public string Nonce { get; set; } = string.Empty;
    public string Ciphertext { get; set; } = string.Empty;
    public int ChunkCount { get; set; }
    public int Size { get; set; }
    public string UpdatedAt { get; set; } = string.Empty;
    public string DeviceId { get; set; } = string.Empty;
}

public static class SyncJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
        MaxDepth = 32,
        WriteIndented = false
    };
}
