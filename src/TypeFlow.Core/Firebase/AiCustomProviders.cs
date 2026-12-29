using System.Text;
using System.Text.RegularExpressions;

namespace TypeFlow.Core;

/// <summary>
/// Validation and catalog helpers for user-defined OpenAI-compatible providers. Base URLs are
/// user supplied (unlike the built-in presets), so only https or loopback http is accepted.
/// </summary>
public static class AiCustomProviders
{
    public const int MaxCount = 20;
    public const int MaxNameChars = 60;
    public const int MaxUrlChars = 500;

    private static readonly Regex IdPattern = new(@"^custom-[0-9a-f]{12}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool IsValidId(string? id) => id is not null && IdPattern.IsMatch(id);

    public static string NewId(IEnumerable<string>? existing)
    {
        var used = new HashSet<string>(existing ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        for (int attempt = 0; attempt < 8; attempt++)
        {
            string id = "custom-" + Guid.NewGuid().ToString("N")[..12];
            if (!used.Contains(id)) return id;
        }
        return "custom-" + Guid.NewGuid().ToString("N")[..12];
    }

    public static bool TryNormalizeName(string? value, out string normalized)
    {
        normalized = string.Empty;
        var builder = new StringBuilder();
        bool pendingSpace = false;
        foreach (char c in (value ?? string.Empty).Trim())
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }
            if (pendingSpace)
            {
                if (builder.Length + 1 > MaxNameChars) return false;
                builder.Append(' ');
                pendingSpace = false;
            }
            if (builder.Length + 1 > MaxNameChars) return false;
            builder.Append(c);
        }
        normalized = builder.ToString().Trim();
        return normalized.Length > 0;
    }

    public static bool TryNormalizeBaseUrl(string? value, out string normalized)
    {
        normalized = string.Empty;
        string raw = (value ?? string.Empty).Trim();
        if (raw.Length == 0 || raw.Length > MaxUrlChars) return false;
        if (raw.IndexOf('?') >= 0 || raw.IndexOf('#') >= 0) return false;
        foreach (char c in raw)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c)) return false;
        }
        if (!Uri.TryCreate(raw, UriKind.Absolute, out Uri? uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)) return false;
        if (uri.Scheme == Uri.UriSchemeHttp && !FirebaseHttp.IsLoopbackHost(uri.Host)) return false;
        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) return false;
        if (string.IsNullOrWhiteSpace(uri.Host)) return false;
        string clean = uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        const string chatSuffix = "/chat/completions";
        if (clean.EndsWith(chatSuffix, StringComparison.OrdinalIgnoreCase))
            clean = clean[..^chatSuffix.Length].TrimEnd('/');
        if (clean.Length == 0 || clean.Length > MaxUrlChars) return false;
        if (!Uri.TryCreate(clean, UriKind.Absolute, out Uri? check) || string.IsNullOrWhiteSpace(check.Host)) return false;
        normalized = clean;
        return true;
    }

    public static string NormalizeModel(string? value) => AiService.NormalizeModel(value, string.Empty);

    /// <summary>Trims, validates, drops duplicates and caps the stored custom provider list.</summary>
    public static List<AiCustomProvider> Normalize(IEnumerable<AiCustomProvider>? items)
    {
        var result = new List<AiCustomProvider>();
        if (items is null) return result;
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (AiCustomProvider? item in items)
        {
            if (item is null || result.Count >= MaxCount) continue;
            string id = (item.Id ?? string.Empty).Trim().ToLowerInvariant();
            if (!IsValidId(id) || !ids.Add(id)) continue;
            if (!TryNormalizeName(item.Name, out string name) || !names.Add(name)) continue;
            if (!TryNormalizeBaseUrl(item.BaseUrl, out string baseUrl)) continue;
            string model = NormalizeModel(item.Model);
            if (model.Length == 0) continue;
            result.Add(new AiCustomProvider { Id = id, Name = name, BaseUrl = baseUrl, Model = model });
        }
        return result;
    }

    public static List<AiProviderPreset> ToPresets(IEnumerable<AiCustomProvider>? items)
    {
        var presets = new List<AiProviderPreset>();
        foreach (AiCustomProvider item in Normalize(items))
        {
            presets.Add(new AiProviderPreset(
                item.Id,
                string.Empty,
                AiProtocol.OpenAiCompatible,
                item.BaseUrl,
                item.Model,
                RequiresKey: false,
                SupportsVision: true,
                IsCustom: true,
                DisplayName: item.Name));
        }
        return presets;
    }
}
