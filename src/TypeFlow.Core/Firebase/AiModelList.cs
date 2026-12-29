using System.Text.Json;

namespace TypeFlow.Core;

/// <summary>
/// Pure, testable helpers for the model lists returned by the BYOK providers' /models endpoints.
/// Every returned model is kept (no chat-only filtering): the provider list is shown as-is after
/// trimming, validating ids with <see cref="AiService.NormalizeModel"/>, de-duplicating, sorting
/// alphabetically and capping the count.
/// </summary>
public static class AiModelList
{
    public const int MaxModels = 1000;

    /// <summary>Gemini: {"models":[{"name":"models/gemini-2.5-flash",...}],"nextPageToken":"..."}.</summary>
    public static List<string> ParseGemini(string json) => ParseGemini(json, out _);

    public static List<string> ParseGemini(string json, out string? nextPageToken)
    {
        nextPageToken = null;
        var ids = new List<string>();
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return ids;
        if (root.TryGetProperty("nextPageToken", out JsonElement token) && token.ValueKind == JsonValueKind.String)
            nextPageToken = token.GetString();
        if (!root.TryGetProperty("models", out JsonElement models) || models.ValueKind != JsonValueKind.Array)
            return ids;
        foreach (JsonElement model in models.EnumerateArray())
        {
            if (model.ValueKind != JsonValueKind.Object) continue;
            if (!model.TryGetProperty("name", out JsonElement name) || name.ValueKind != JsonValueKind.String) continue;
            string id = (name.GetString() ?? string.Empty).Trim();
            if (id.StartsWith("models/", StringComparison.Ordinal)) id = id["models/".Length..];
            ids.Add(id);
        }
        return Clean(ids);
    }

    /// <summary>
    /// OpenAI-compatible and Ollama: {"data":[{"id":"model-id"},...]}; also accepts the native
    /// Ollama /api/tags shape {"models":[{"name":"llama3.1:latest"}]} and plain string arrays.
    /// </summary>
    public static List<string> ParseOpenAi(string json)
    {
        var ids = new List<string>();
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return ids;
        if (root.TryGetProperty("data", out JsonElement data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in data.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("id", out JsonElement idEl) && idEl.ValueKind == JsonValueKind.String)
                    ids.Add(idEl.GetString() ?? string.Empty);
                else if (item.ValueKind == JsonValueKind.String)
                    ids.Add(item.GetString() ?? string.Empty);
            }
        }
        else if (root.TryGetProperty("models", out JsonElement models) && models.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in models.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    ids.Add(item.GetString() ?? string.Empty);
                    continue;
                }
                if (item.ValueKind != JsonValueKind.Object) continue;
                string? id = item.TryGetProperty("name", out JsonElement nameEl) && nameEl.ValueKind == JsonValueKind.String ? nameEl.GetString()
                    : item.TryGetProperty("model", out JsonElement modelEl) && modelEl.ValueKind == JsonValueKind.String ? modelEl.GetString() : null;
                if (!string.IsNullOrWhiteSpace(id)) ids.Add(id);
            }
        }
        return Clean(ids);
    }

    private static readonly HashSet<string> NonChatTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "embed", "embedding", "embeddings", "bge", "e5", "nomic", "mxbai", "minilm", "snowflake",
        "whisper", "tts", "dall", "rerank", "moderation", "audio", "image", "flux", "diffusion",
        "voice", "imagine", "speech", "transcribe", "transcription", "realtime", "ocr", "video", "music",
        "decision", "imagen", "aqa", "veo", "babbage", "davinci", "computer-use"
    };

    /// <summary>
    /// Picks the model to switch to when the stored model is not in the provider's returned list:
    /// the provider's preferred default when it is listed and chat-like, else the first chat-like id
    /// (embedding/audio/image models are skipped by name), falling back to the first model. Returns
    /// null when the stored model is already present (keep it) or the list is empty.
    /// </summary>
    public static string? PickDefault(string? current, IEnumerable<string>? models, string? preferred = null)
    {
        List<string> list = Clean(models);
        if (list.Count == 0) return null;
        string cleanCurrent = current?.Trim() ?? string.Empty;
        if (cleanCurrent.Length > 0 && list.Contains(cleanCurrent, StringComparer.OrdinalIgnoreCase)) return null;
        string cleanPreferred = preferred?.Trim() ?? string.Empty;
        if (cleanPreferred.Length > 0 && !IsNonChatModel(cleanPreferred) &&
            list.Contains(cleanPreferred, StringComparer.OrdinalIgnoreCase))
            return cleanPreferred;
        foreach (string model in list)
            if (!IsNonChatModel(model)) return model;
        return list[0];
    }

    /// <summary>
    /// Picks a replacement after a request to the stored model failed with ModelNotFound: the
    /// preferred provider default when it is listed and not the failed id, else the first chat-like
    /// model in the list (the failed id is never returned again). Returns null when no alternative
    /// exists.
    /// </summary>
    public static string? PickAlternative(string? preferred, string? failed, IEnumerable<string>? models)
    {
        List<string> list = Clean(models);
        if (list.Count == 0) return null;
        string cleanFailed = failed?.Trim() ?? string.Empty;
        var candidates = new List<string>();
        foreach (string model in list)
        {
            if (cleanFailed.Length > 0 && string.Equals(model, cleanFailed, StringComparison.OrdinalIgnoreCase)) continue;
            candidates.Add(model);
        }
        if (candidates.Count == 0) return null;
        string cleanPreferred = preferred?.Trim() ?? string.Empty;
        if (cleanPreferred.Length > 0 && !IsNonChatModel(cleanPreferred))
        {
            foreach (string model in candidates)
                if (string.Equals(model, cleanPreferred, StringComparison.OrdinalIgnoreCase)) return model;
        }
        foreach (string model in candidates)
            if (!IsNonChatModel(model)) return model;
        return candidates[0];
    }

    private static bool IsNonChatModel(string model)
    {
        foreach (string token in model.Split(new[] { ':', '/', '-', '.', '_' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (NonChatTokens.Contains(token)) return true;
            if (token.StartsWith("embed", StringComparison.OrdinalIgnoreCase) ||
                token.StartsWith("dall", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>Trim, drop invalid ids, de-duplicate (case-insensitive), sort and cap.</summary>
    public static List<string> Clean(IEnumerable<string?>? ids)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        if (ids is not null)
        {
            foreach (string? raw in ids)
            {
                string trimmed = (raw ?? string.Empty).Trim();
                if (trimmed.Length == 0) continue;
                string valid = AiService.NormalizeModel(trimmed, string.Empty);
                if (valid.Length == 0 || !seen.Add(valid)) continue;
                result.Add(valid);
            }
        }
        result.Sort(StringComparer.OrdinalIgnoreCase);
        if (result.Count > MaxModels) result.RemoveRange(MaxModels, result.Count - MaxModels);
        return result;
    }
}
