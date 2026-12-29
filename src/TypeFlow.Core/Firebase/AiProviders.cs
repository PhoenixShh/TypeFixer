namespace TypeFlow.Core;

public enum AiProtocol
{
    Gemini,
    OpenAiCompatible,
    /// <summary>Firebase AI Logic proxy (Gemini Developer API backend) with the user's Google sign-in.</summary>
    FirebaseAi
}

/// <summary>
/// AI provider description. Built-in presets use fixed endpoints; custom presets are built from
/// validated user definitions stored in settings and only ever talk to the URL the user entered.
/// </summary>
public sealed record AiProviderPreset(
    string Id,
    string NameKey,
    AiProtocol Protocol,
    string BaseUrl,
    string DefaultModel,
    bool RequiresKey = true,
    bool SupportsVision = true,
    bool IsCustom = false,
    string? DisplayName = null);

public static class AiProviders
{
    public const string Cloud = "cloud";
    public const string Firebase = "firebase";
    public const string Gemini = "gemini";
    public const string LegacyByok = "byok";
    public const string DefaultId = Gemini;
    public const string DefaultModel = "gemini-3.5-flash-lite";

    public static readonly IReadOnlyList<AiProviderPreset> All = new[]
    {
        new AiProviderPreset(Gemini, "AiProviderGemini", AiProtocol.Gemini,
            "https://generativelanguage.googleapis.com/v1beta", "gemini-3.5-flash-lite"),
        // Same fixed endpoint the official Firebase AI Logic SDKs call; auth is the user's Firebase
        // ID token, so no API key is stored on the device.
        new AiProviderPreset(Firebase, "AiProviderFirebase", AiProtocol.FirebaseAi,
            "https://firebasevertexai.googleapis.com/v1beta", "gemini-3.5-flash-lite", RequiresKey: false),
        new AiProviderPreset("openai", "AiProviderOpenAi", AiProtocol.OpenAiCompatible,
            "https://api.openai.com/v1", "gpt-5.4-mini"),
        new AiProviderPreset("groq", "AiProviderGroq", AiProtocol.OpenAiCompatible,
            "https://api.groq.com/openai/v1", "qwen/qwen3.8-27b"),
        new AiProviderPreset("deepseek", "AiProviderDeepSeek", AiProtocol.OpenAiCompatible,
            "https://api.deepseek.com/v1", "deepseek-chat", SupportsVision: false),
        new AiProviderPreset("openrouter", "AiProviderOpenRouter", AiProtocol.OpenAiCompatible,
            "https://openrouter.ai/api/v1", "openai/gpt-4o-mini"),
        new AiProviderPreset("xai", "AiProviderXai", AiProtocol.OpenAiCompatible,
            "https://api.grok.com/v1", "grok-4.7"),
        new AiProviderPreset("ollama", "AiProviderOllama", AiProtocol.OpenAiCompatible,
            "http://localhost:11434/v1", "llama3.1", RequiresKey: false)
    };

    private static AiProviderPreset[] _custom = Array.Empty<AiProviderPreset>();

    public static IReadOnlyList<AiProviderPreset> Custom => _custom;

    public static bool IsCloud(string? id) =>
        string.Equals(id?.Trim(), Cloud, StringComparison.OrdinalIgnoreCase);

    public static bool IsBuiltInId(string? id)
    {
        string clean = id?.Trim() ?? string.Empty;
        if (clean.Length == 0) return false;
        foreach (AiProviderPreset preset in All)
        {
            if (string.Equals(preset.Id, clean, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>Replaces the runtime catalog of validated custom providers.</summary>
    public static void SetCustomProviders(IEnumerable<AiProviderPreset>? presets)
    {
        var clean = new List<AiProviderPreset>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (presets is not null)
        {
            foreach (AiProviderPreset preset in presets)
            {
                if (preset is null || !preset.IsCustom || !AiCustomProviders.IsValidId(preset.Id)) continue;
                if (IsBuiltInId(preset.Id) || !seen.Add(preset.Id)) continue;
                if (!AiCustomProviders.TryNormalizeBaseUrl(preset.BaseUrl, out _)) continue;
                if (AiService.NormalizeModel(preset.DefaultModel, string.Empty).Length == 0) continue;
                clean.Add(preset);
            }
        }
        _custom = clean.ToArray();
    }

    public static AiProviderPreset? Find(string? id) => Find(id, custom: null);

    public static AiProviderPreset? Find(string? id, IEnumerable<AiProviderPreset>? custom)
    {
        string clean = id?.Trim() ?? string.Empty;
        if (clean.Length == 0) return null;
        if (string.Equals(clean, LegacyByok, StringComparison.OrdinalIgnoreCase))
            return All[0];
        foreach (AiProviderPreset preset in All)
        {
            if (string.Equals(preset.Id, clean, StringComparison.OrdinalIgnoreCase)) return preset;
        }
        IEnumerable<AiProviderPreset> extras = custom ?? _custom;
        foreach (AiProviderPreset preset in extras)
        {
            if (preset.IsCustom && string.Equals(preset.Id, clean, StringComparison.OrdinalIgnoreCase)) return preset;
        }
        return null;
    }

    public static AiProviderPreset Resolve(string? id) => Find(id) ?? All[0];

    public static AiProviderPreset Resolve(string? id, IEnumerable<AiProviderPreset>? custom) =>
        Find(id, custom) ?? All[0];

    /// <summary>
    /// Maps a stored provider id to a supported visible one. Legacy "byok" becomes Gemini, the cloud
    /// function is only kept when this build can reach a deployed function, hidden built-ins are
    /// skipped, and an empty or retired value falls back to the Google-account provider when
    /// Firebase is configured and available.
    /// </summary>
    public static string NormalizeId(
        string? provider,
        bool cloudAvailable,
        bool googleAiAvailable = false,
        IEnumerable<string>? hidden = null,
        IEnumerable<AiProviderPreset>? custom = null)
    {
        var hiddenSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (hidden is not null)
        {
            foreach (string? id in hidden)
            {
                if (!string.IsNullOrWhiteSpace(id)) hiddenSet.Add(id.Trim());
            }
        }
        List<AiProviderPreset> extra = custom?.ToList() ?? _custom.ToList();
        string fallback = FallbackId(cloudAvailable, googleAiAvailable, hiddenSet);
        string clean = provider?.Trim() ?? string.Empty;
        if (clean.Length == 0) return fallback;
        if (IsCloud(clean)) return cloudAvailable ? Cloud : fallback;
        AiProviderPreset? resolved = Find(clean, extra);
        if (resolved is null) return fallback;
        // The Google-account provider is only valid when this build can actually sign in.
        if (resolved.Id == Firebase) return googleAiAvailable ? Firebase : fallback;
        if (resolved.IsCustom) return resolved.Id;
        if (hiddenSet.Contains(resolved.Id)) return fallback;
        return resolved.Id;
    }

    private static string FallbackId(bool cloudAvailable, bool googleAiAvailable, HashSet<string> hidden)
    {
        if (googleAiAvailable && !hidden.Contains(Firebase)) return Firebase;
        foreach (AiProviderPreset preset in All)
        {
            if (preset.Id == Firebase) continue;
            if (!hidden.Contains(preset.Id)) return preset.Id;
        }
        if (cloudAvailable) return Cloud;
        return All[0].Id;
    }
}
