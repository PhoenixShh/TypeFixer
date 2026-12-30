using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TypeFlow.Core;

public static class AiTasks
{
    public const string Translate = "translate";
    public const string CleanOcr = "clean_ocr";
    public const string Rewrite = "rewrite";
    public const string Summarize = "summarize";

    public static bool IsValid(string? task) => task is Translate or CleanOcr or Rewrite or Summarize;
}

public static class AiTones
{
    public const string Clear = "clear";
    public const string Formal = "formal";
    public const string Concise = "concise";

    public static bool IsValid(string? tone) => tone is Clear or Formal or Concise;
}

public enum AiError
{
    NotConfigured,
    ConsentRequired,
    NotSignedIn,
    MissingKey,
    InvalidInput,
    AuthRequired,
    QuotaExceeded,
    Network,
    ProviderError,
    ModelNotFound,
    ProviderUnavailable,
    Timeout,
    RegionBlocked,
    CloudUnavailable,
    VisionUnsupported,
    /// <summary>Firebase AI Logic is not enabled for the project (console "Get started" missing).</summary>
    ServiceNotEnabled,
    /// <summary>Firebase App Check rejected the request or the debug-token exchange failed.</summary>
    AppCheckFailed,
    /// <summary>The provider rejected a well-formed request and explained why (shown to the user).</summary>
    ProviderRejected,
    /// <summary>The text or request is longer than the model's context/request limit.</summary>
    InputTooLong,
    /// <summary>The whole text is longer than the client-side total limit (MaxTotalChars).</summary>
    InputLimit,
    /// <summary>The provider has no /models endpoint; the manually entered model stays usable.</summary>
    ModelListUnavailable,
    /// <summary>The selected provider was removed/unknown; never fall back to another host with its key.</summary>
    ProviderRemoved
}

public sealed class AiException : Exception
{
    public AiError Code { get; }

    /// <summary>Raw provider error text when the provider explained a rejection or model error.</summary>
    public string? ProviderMessage { get; }

    public AiException(AiError code, string message, Exception? inner = null, string? providerMessage = null)
        : base(message, inner)
    {
        Code = code;
        ProviderMessage = providerMessage;
    }
}

/// <summary>Helpers for turning provider error text into a short single-line UI detail.</summary>
public static class AiErrorDetail
{
    public const int MaxDisplayChars = 140;

    public static string Shorten(string? text, int maxChars = MaxDisplayChars)
    {
        if (maxChars < 1) maxChars = 1;
        string raw = (text ?? string.Empty).Trim();
        if (raw.Length == 0) return string.Empty;
        var builder = new StringBuilder(Math.Min(raw.Length, maxChars + 8));
        bool pendingSpace = false;
        bool truncated = false;
        foreach (char c in raw)
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }
            if (pendingSpace)
            {
                if (builder.Length >= maxChars) { truncated = true; break; }
                builder.Append(' ');
                pendingSpace = false;
            }
            if (builder.Length >= maxChars) { truncated = true; break; }
            builder.Append(c);
        }
        string clean = builder.ToString().TrimEnd();
        if (!truncated) return clean;
        return clean.Length <= maxChars - 1 ? clean + "…" : clean[..Math.Max(1, maxChars - 1)].TrimEnd() + "…";
    }
}

public sealed record AiRequest(string Task, string Text, string? TargetLanguage = null, string? Tone = null);

/// <summary>PNG image sent to a vision capable provider for text extraction.</summary>
public sealed record AiVisionRequest(byte[] ImagePng, string? LanguageHint = null);

public sealed record AiProviderSettings(string Provider, string? ByokKey, string Model, bool ConsentGranted);

public sealed record AiResponse(string Text, string Provider, string Model, bool ModelSwitched = false);

/// <summary>
/// DPAPI-protected API keys, one file per provider so a key is never sent to a different
/// provider. The single file from 1.6.0 (ai-key.bin) is treated as the Gemini key.
/// </summary>
public static class ByokKeyStore
{
    private const string LegacyFileName = "ai-key.bin";
    private const string LegacyScope = "AiKey";
    // ai-key- + id (53) + .bin stays within the 64-character secret file-name limit.
    private static readonly Regex SecretIdPattern = new(@"^[a-z0-9][a-z0-9._-]{0,52}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static string FileNameFor(string providerId) => "ai-key-" + providerId + ".bin";
    private static string ScopeFor(string providerId) => "AiKey-" + providerId;

    private static string ProviderId(string? providerId)
    {
        string raw = providerId?.Trim() ?? string.Empty;
        if (raw.Length == 0 || string.Equals(raw, AiProviders.LegacyByok, StringComparison.OrdinalIgnoreCase))
            return AiProviders.Gemini;
        AiProviderPreset? preset = AiProviders.Find(raw);
        if (preset is not null) return preset.Id;
        // Custom ids and retired built-ins (cleanup) are safe file-name stems on their own; never
        // fall back to Gemini here or an unknown id would load/delete the Gemini key.
        string lower = raw.ToLowerInvariant();
        return SecretIdPattern.IsMatch(lower) ? lower : string.Empty;
    }

    public static bool Save(string? key) => Save(null, key);

    public static bool Save(string? providerId, string? key)
    {
        string clean = NormalizeKey(key);
        if (clean.Length == 0) return false;
        string id = ProviderId(providerId);
        if (id.Length == 0) return false;
        return LocalSecretStore.Save(FileNameFor(id), ScopeFor(id), Encoding.UTF8.GetBytes(clean));
    }

    public static string? Load() => Load(null);

    public static string? Load(string? providerId)
    {
        string id = ProviderId(providerId);
        if (id.Length == 0) return null;
        byte[]? bytes = LocalSecretStore.Load(FileNameFor(id), ScopeFor(id));
        // Migration: the single key file of 1.6.0 belonged to Gemini only.
        if ((bytes is null || bytes.Length == 0) && id == AiProviders.Gemini)
            bytes = LocalSecretStore.Load(LegacyFileName, LegacyScope);
        if (bytes is null || bytes.Length == 0 || bytes.Length > 1024) return null;
        string key = NormalizeKey(Encoding.UTF8.GetString(bytes));
        return key.Length == 0 ? null : key;
    }

    public static bool HasKey(string? providerId) => Load(providerId) is not null;

    public static void Delete() => Delete(null);

    public static void Delete(string? providerId)
    {
        string id = ProviderId(providerId);
        if (id.Length == 0) return;
        LocalSecretStore.Delete(FileNameFor(id));
        if (id == AiProviders.Gemini) LocalSecretStore.Delete(LegacyFileName);
    }

    /// <summary>
    /// Trims the key, drops invisible format characters that sneak in when pasting, and rejects
    /// anything with inner whitespace or control characters.
    /// </summary>
    public static string NormalizeKey(string? key)
    {
        string trimmed = key?.Trim() ?? string.Empty;
        var builder = new StringBuilder(trimmed.Length);
        foreach (char c in trimmed)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format)
                continue;
            if (char.IsWhiteSpace(c) || char.IsControl(c)) return string.Empty;
            builder.Append(c);
        }
        string clean = builder.ToString();
        if (clean.Length < 10 || clean.Length > 256) return string.Empty;
        return clean;
    }
}

public static class AiPromptBuilder
{
    public const int MaxInputChars = 8000;

    /// <summary>Longer texts are split into MaxInputChars chunks; this is the overall ceiling.</summary>
    public const int MaxTotalChars = 100000;

    private static readonly Dictionary<string, string> LanguageNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["fa"] = "Persian (Farsi)",
        ["en"] = "English",
        ["ar"] = "Arabic",
        ["ru"] = "Russian",
        ["de"] = "German",
        ["fr"] = "French",
        ["es"] = "Spanish",
        ["tr"] = "Turkish",
        ["zh"] = "Simplified Chinese"
    };

    public static string LanguageName(string? code)
    {
        string clean = (code ?? string.Empty).Trim();
        if (LanguageNames.TryGetValue(clean, out string? name)) return name;
        return clean.Length > 0 ? clean : "the target language";
    }

    /// <summary>Formats a selection such as "fa+en" or "fa,en" for prompts.</summary>
    public static string LanguageHintText(string? hint)
    {
        if (string.IsNullOrWhiteSpace(hint)) return string.Empty;
        var names = new List<string>();
        foreach (string part in hint.Split(new[] { '+', ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string name = LanguageName(part);
            if (!names.Contains(name, StringComparer.OrdinalIgnoreCase)) names.Add(name);
        }
        return string.Join(", ", names);
    }

    public static void Validate(AiRequest request)
    {
        ValidateOptions(request);
        string text = request.Text?.Trim() ?? string.Empty;
        if (text.Length > MaxInputChars)
            throw new AiException(AiError.InputTooLong, "Text is longer than the per-request AI limit.");
    }

    /// <summary>
    /// Overall validation used before chunking: the task, target language and tone must be valid,
    /// the text must not be empty and must fit the total limit (long texts are split into
    /// MaxInputChars chunks by <see cref="AiService.RunAsync"/>).
    /// </summary>
    public static void ValidateOverall(AiRequest request)
    {
        ValidateOptions(request);
        string text = request.Text?.Trim() ?? string.Empty;
        if (text.Length > MaxTotalChars)
            throw new AiException(AiError.InputLimit, "Text is longer than the total AI limit.");
    }

    private static void ValidateOptions(AiRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!AiTasks.IsValid(request.Task)) throw new AiException(AiError.InvalidInput, "Unsupported AI task.");
        string text = request.Text?.Trim() ?? string.Empty;
        if (text.Length == 0) throw new AiException(AiError.InvalidInput, "Text is empty.");
        if (request.Task == AiTasks.Translate)
        {
            string target = request.TargetLanguage?.Trim() ?? string.Empty;
            if (!System.Text.RegularExpressions.Regex.IsMatch(target, "^[a-z]{2,3}$"))
                throw new AiException(AiError.InvalidInput, "Target language is invalid.");
        }
        if (request.Task == AiTasks.Rewrite && !AiTones.IsValid(request.Tone ?? AiTones.Clear))
            throw new AiException(AiError.InvalidInput, "Rewrite tone is invalid.");
    }

    public static (string System, string User) Build(AiRequest request)
    {
        Validate(request);
        string text = request.Text.Trim();
        switch (request.Task)
        {
            case AiTasks.Translate:
                return (
                    $"You are a precise professional translator. Translate the user's text into {LanguageName(request.TargetLanguage)}. " +
                    "Preserve meaning, tone, line breaks, numbers, and formatting. Output only the translation, with no explanations, quotes, or notes.",
                    text);
            case AiTasks.CleanOcr:
                return (
                    "You are an OCR post-processor. Correct recognition errors, broken words, spacing and punctuation in the user's OCR text " +
                    "while preserving the original language or languages, line breaks, numbers, and meaning. " +
                    "Never translate, summarize, or add content. Output only the corrected text.",
                    text);
            case AiTasks.Rewrite:
                string style = (request.Tone ?? AiTones.Clear) switch
                {
                    AiTones.Formal => "more formal and professional",
                    AiTones.Concise => "more concise and direct",
                    _ => "clearer, smoother and more natural"
                };
                return (
                    $"Rewrite the user's text in its original language so it is {style}. Preserve all facts and meaning. " +
                    "Output only the rewritten text.",
                    text);
            case AiTasks.Summarize:
                return (
                    "Summarize the user's text in its original language in a few concise sentences or short bullet points. " +
                    "Output only the summary.",
                    text);
            default:
                throw new AiException(AiError.InvalidInput, "Unsupported AI task.");
        }
    }

    public static (string System, string User) BuildVision(string? languageHint)
    {
        string hint = LanguageHintText(languageHint);
        string user = "Transcribe all text in this image." +
                      (hint.Length > 0 ? " The text may be in " + hint + " or mixed with other languages." : string.Empty);
        return (
            "You are a precise OCR engine. Transcribe all visible text in the image exactly as written, preserving the original " +
            "language or languages, line breaks, reading order, numbers and punctuation. Do not translate, summarize, explain " +
            "or describe the image. Output only the transcribed text.",
            user);
    }
}

/// <summary>
/// AI client with two paths: the Firebase Cloud Function proxy (key stays server-side; text only)
/// and direct provider APIs using the user's own key (BYOK, stored with DPAPI). BYOK supports
/// Gemini and any OpenAI-compatible chat completions endpoint from the built-in or custom providers.
/// No request is made without explicit consent and user action.
/// </summary>
public sealed class AiService
{
    private const int MaxResponseBytes = 1024 * 1024;
    private const int MaxImageBytes = 4 * 1024 * 1024;
    private const int TimeoutSeconds = 45;
    private const int ByokTimeoutSeconds = 90;
    private const int OllamaTimeoutSeconds = 180;
    private const int ModelListTimeoutSeconds = 15;
    private const int ModelListMaxResponseBytes = 4 * 1024 * 1024;
    private const int ModelListMaxPages = 5;
    private const string AppCheckBaseUrl = "https://content-firebaseappcheck.googleapis.com/v1";
    private const int AppCheckDefaultTtlSeconds = 1800;

    private readonly FirebaseClientConfig _config;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _appCheckLock = new(1, 1);
    private string? _appCheckToken;
    private DateTime _appCheckRefreshAtUtc = DateTime.MinValue;

    public AiService(FirebaseClientConfig config, HttpMessageHandler? handler = null)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        // Timeouts are applied per request with a linked token (local models need much longer than
        // cloud providers), so the shared HttpClient itself never times out.
        _http = FirebaseHttp.CreateClient(handler, Timeout.InfiniteTimeSpan);
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", FirebaseHttp.UserAgent);
    }

    public async Task<AiResponse> RunAsync(
        AiRequest request,
        AiProviderSettings settings,
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize,
        CancellationToken cancellationToken = default,
        Action<int, int>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(authorize);
        AiPromptBuilder.ValidateOverall(request);
        if (!settings.ConsentGranted)
            throw new AiException(AiError.ConsentRequired, "AI consent has not been accepted.");
        string text = request.Text.Trim();
        if (text.Length <= AiPromptBuilder.MaxInputChars)
        {
            progress?.Invoke(1, 1);
            bool singleCloud = AiProviders.IsCloud(settings.Provider);
            AiProviderPreset? singlePreset = singleCloud ? null : RequireProvider(settings.Provider);
            string singleModel = singleCloud
                ? NormalizeModel(settings.Model, AiProviders.DefaultModel)
                : NormalizeModel(settings.Model, singlePreset!.DefaultModel);
            var singleState = new ChunkRunState(singleCloud ? AiProviders.Cloud : singlePreset!.Id, singleModel);
            ChunkOutcome singleOutcome = await RunTextChunkAsync(request with { Text = text }, settings, singleState, authorize, cancellationToken).ConfigureAwait(false);
            string singleText = singleOutcome.Text;
            if (request.Task == AiTasks.Summarize && singleOutcome.Split)
                singleText = await ReduceSummaryAsync(singleText, request, settings, singleState, authorize, cancellationToken, progress, alreadyReduced: false).ConfigureAwait(false);
            return new AiResponse(singleText, singleState.Provider, singleState.DisplayModel ?? singleState.Model, singleState.Switched);
        }
        List<string> chunks = AiTextChunker.Split(text, AiPromptBuilder.MaxInputChars);
        if (chunks.Count == 0) throw new AiException(AiError.InvalidInput, "Text is empty.");
        bool cloud = AiProviders.IsCloud(settings.Provider);
        AiProviderPreset? preset = cloud ? null : RequireProvider(settings.Provider);
        string model = cloud
            ? NormalizeModel(settings.Model, AiProviders.DefaultModel)
            : NormalizeModel(settings.Model, preset!.DefaultModel);
        var state = new ChunkRunState(cloud ? AiProviders.Cloud : preset!.Id, model);
        var results = new List<string>(chunks.Count);
        for (int i = 0; i < chunks.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Invoke(i + 1, chunks.Count);
            results.Add((await RunTextChunkAsync(request with { Text = chunks[i] }, settings, state, authorize, cancellationToken).ConfigureAwait(false)).Text);
        }
        if (request.Task == AiTasks.Summarize)
        {
            string partial = string.Join("\n\n", results);
            string final = await ReduceSummaryAsync(partial, request, settings, state, authorize, cancellationToken, progress, alreadyReduced: false).ConfigureAwait(false);
            return new AiResponse(final, state.Provider, state.DisplayModel ?? state.Model, state.Switched);
        }
        return new AiResponse(string.Join("\n\n", results), state.Provider, state.DisplayModel ?? state.Model, state.Switched);
    }

    public async Task<AiResponse> RunImageAsync(
        AiVisionRequest request,
        AiProviderSettings settings,
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(authorize);
        if (!settings.ConsentGranted)
            throw new AiException(AiError.ConsentRequired, "AI consent has not been accepted.");
        byte[] image = request.ImagePng ?? Array.Empty<byte>();
        if (image.Length == 0 || image.Length > MaxImageBytes || !LooksLikePng(image))
            throw new AiException(AiError.InvalidInput, "The image is empty, too large or not a PNG.");
        if (AiProviders.IsCloud(settings.Provider))
            throw new AiException(AiError.VisionUnsupported, "Image extraction needs a personal key provider, not the cloud function.");
        AiProviderPreset preset = RequireProvider(settings.Provider);
        if (!preset.SupportsVision)
            throw new AiException(AiError.VisionUnsupported, preset.Id + " does not support images.");
        string key = ResolveKey(preset, settings.ByokKey);
        string model = NormalizeModel(settings.Model, preset.DefaultModel);
        (string system, string user) = AiPromptBuilder.BuildVision(request.LanguageHint);
        if (preset.Protocol == AiProtocol.FirebaseAi)
            return await SendFirebaseAiAsync(preset, model, system, user, image, authorize, cancellationToken).ConfigureAwait(false);
        if (preset.Protocol == AiProtocol.Gemini)
            return await SendGeminiAsync(preset, model, key, system, user, image, cancellationToken).ConfigureAwait(false);
        return await SendWithModelFallbackAsync(preset, key, model,
            candidate => SendOpenAiAsync(preset, candidate, key, system, user, image, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    private async Task<AiResponse> RunTextOnceAsync(
        AiRequest request,
        AiProviderSettings settings,
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize,
        CancellationToken cancellationToken)
    {
        if (AiProviders.IsCloud(settings.Provider))
            return await RunCloudAsync(request, settings, authorize, cancellationToken).ConfigureAwait(false);
        AiProviderPreset preset = RequireProvider(settings.Provider);
        (string system, string user) = AiPromptBuilder.Build(request);
        string model = NormalizeModel(settings.Model, preset.DefaultModel);
        if (preset.Protocol == AiProtocol.FirebaseAi)
            return await SendFirebaseAiAsync(preset, model, system, user, null, authorize, cancellationToken).ConfigureAwait(false);
        string key = ResolveKey(preset, settings.ByokKey);
        if (preset.Protocol == AiProtocol.Gemini)
            return await SendGeminiAsync(preset, model, key, system, user, null, cancellationToken).ConfigureAwait(false);
        return await SendWithModelFallbackAsync(preset, key, model,
            candidate => SendOpenAiAsync(preset, candidate, key, system, user, null, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    private async Task<ChunkOutcome> RunTextChunkAsync(
        AiRequest chunk,
        AiProviderSettings settings,
        ChunkRunState state,
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize,
        CancellationToken cancellationToken,
        int depth = 0)
    {
        try
        {
            AiResponse response = await RunTextOnceAsync(chunk, state.Apply(settings), authorize, cancellationToken).ConfigureAwait(false);
            state.Observe(response);
            return new ChunkOutcome(response.Text, Split: false);
        }
        catch (AiException ex) when (ex.Code == AiError.InputTooLong && chunk.Text.Length > AiTextChunker.MinSplitChars && depth < 4)
        {
            // The provider's model has a smaller context than the request: retry the chunk as two halves.
            List<string> pieces = AiTextChunker.SplitInHalf(chunk.Text);
            if (pieces.Count < 2) throw;
            var parts = new List<string>(pieces.Count);
            foreach (string piece in pieces)
            {
                cancellationToken.ThrowIfCancellationRequested();
                parts.Add((await RunTextChunkAsync(chunk with { Text = piece }, settings, state, authorize, cancellationToken, depth + 1).ConfigureAwait(false)).Text);
            }
            return new ChunkOutcome(string.Join("\n\n", parts), Split: true);
        }
    }

    /// <summary>
    /// Collapses partial summaries (from map chunks or from a chunk that had to be split after
    /// InputTooLong) into one summary: folds oversized text level by level while it exceeds the
    /// per-request limit, then asks for a final consolidated summary. Throws InputTooLong rather
    /// than silently dropping text if the model never shrinks the summary.
    /// </summary>
    private async Task<string> ReduceSummaryAsync(
        string partial,
        AiRequest request,
        AiProviderSettings settings,
        ChunkRunState state,
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize,
        CancellationToken cancellationToken,
        Action<int, int>? progress,
        bool alreadyReduced)
    {
        for (int guard = 0; guard < 4 && partial.Length > AiPromptBuilder.MaxInputChars; guard++)
        {
            List<string> reduceChunks = AiTextChunker.Split(partial, AiPromptBuilder.MaxInputChars);
            if (reduceChunks.Count < 2) break;
            var reduced = new List<string>(reduceChunks.Count);
            for (int i = 0; i < reduceChunks.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Invoke(i + 1, reduceChunks.Count);
                reduced.Add((await RunTextChunkAsync(request with { Text = reduceChunks[i] }, settings, state, authorize, cancellationToken).ConfigureAwait(false)).Text);
            }
            partial = string.Join("\n\n", reduced);
        }
        if (partial.Length > AiPromptBuilder.MaxInputChars)
            throw new AiException(AiError.InputTooLong, "The summary is still longer than the AI input limit after several reduction passes.");
        ChunkOutcome finalOutcome = await RunTextChunkAsync(request with { Text = partial }, settings, state, authorize, cancellationToken).ConfigureAwait(false);
        string final = finalOutcome.Text;
        // If the model's context forced the reduce request itself to be split, fold the parts once more.
        if (finalOutcome.Split && !alreadyReduced)
            final = await ReduceSummaryAsync(final, request, settings, state, authorize, cancellationToken, progress, alreadyReduced: true).ConfigureAwait(false);
        return final;
    }

    private readonly record struct ChunkOutcome(string Text, bool Split);

    /// <summary>
    /// Sends the request with the selected model; when the provider reports that the model is
    /// unavailable (decommissioned, retired, not on this account, ...), fetches the provider's model
    /// list once, picks a replacement (the preset default when listed, else the first chat-like
    /// model) and retries once. The response then carries ModelSwitched=true so the UI can persist it.
    /// </summary>
    private async Task<AiResponse> SendWithModelFallbackAsync(
        AiProviderPreset preset,
        string key,
        string model,
        Func<string, Task<AiResponse>> send,
        CancellationToken cancellationToken)
    {
        try
        {
            return await send(model).ConfigureAwait(false);
        }
        catch (AiException ex) when (ex.Code == AiError.ModelNotFound && preset.Protocol == AiProtocol.OpenAiCompatible)
        {
            IReadOnlyList<string>? models = null;
            try
            {
                models = await ListModelsAsync(preset.Id, key, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                // Listing failed (same key/network problem or an unusable list response): keep the
                // original model error below.
            }
            string? alternative = AiModelList.PickAlternative(preset.DefaultModel, model, models);
            if (alternative is null || string.Equals(alternative, model, StringComparison.OrdinalIgnoreCase))
                throw;
            AiResponse response = await send(alternative).ConfigureAwait(false);
            return response with { Model = alternative, ModelSwitched = true };
        }
    }

    private sealed class ChunkRunState
    {
        public ChunkRunState(string provider, string model)
        {
            Provider = provider;
            Model = model;
        }

        public string Provider { get; private set; }
        public string Model { get; private set; }
        public string? DisplayModel { get; private set; }
        public bool Switched { get; private set; }

        public AiProviderSettings Apply(AiProviderSettings settings) => settings with { Provider = Provider, Model = Model };

        public void Observe(AiResponse response)
        {
            if (!AiProviders.IsCloud(response.Provider) && AiProviders.Find(response.Provider) is { } observed)
                Provider = observed.Id;
            if (response.ModelSwitched && !string.IsNullOrWhiteSpace(response.Model))
            {
                Model = response.Model;
                Switched = true;
            }
            if (!string.IsNullOrWhiteSpace(response.Model))
                DisplayModel = response.ModelSwitched ? Model : response.Model;
        }
    }

    /// <summary>
    /// Resolves a non-cloud provider by id without falling back to Gemini: a removed custom
    /// provider must never receive another provider's key or send that key to another host.
    /// </summary>
    private static AiProviderPreset RequireProvider(string? providerId) =>
        AiProviders.Find(providerId)
        ?? throw new AiException(AiError.ProviderRemoved, "The selected AI provider is no longer available.");

    public static string NormalizeModel(string? model) => NormalizeModel(model, AiProviders.DefaultModel);

    /// <summary>Model ids may contain '/', '.' , '-' and ':' (OpenRouter vendor/model, Ollama tags).</summary>
    public static string NormalizeModel(string? model, string fallback)
    {
        string clean = model?.Trim() ?? string.Empty;
        if (clean.Length is < 2 or > 96) return fallback;
        foreach (char c in clean)
        {
            if (!(char.IsLetterOrDigit(c) || c is '.' or '-' or '_' or '/' or ':')) return fallback;
        }
        return clean;
    }

    /// <summary>
    /// Lists the models offered by a BYOK provider using its fixed base URL. Gemini uses
    /// GET {BaseUrl}/models?pageSize=1000 with x-goog-api-key (following nextPageToken);
    /// OpenAI-compatible providers and Ollama use GET {BaseUrl}/models with a Bearer header only
    /// when a key exists. All returned models are kept (no chat-only filtering). The
    /// Google-account (firebase) and cloud function providers have no public list endpoint and
    /// are rejected with InvalidInput.
    /// </summary>
    public async Task<IReadOnlyList<string>> ListModelsAsync(string providerId, string? byokKey = null, CancellationToken cancellationToken = default)
    {
        if (AiProviders.IsCloud(providerId))
            throw new AiException(AiError.InvalidInput, "Model listing is only available for personal-key providers.");
        AiProviderPreset preset = RequireProvider(providerId);
        if (preset.Protocol == AiProtocol.FirebaseAi)
            throw new AiException(AiError.InvalidInput, "Model listing is only available for personal-key providers.");
        string key = ResolveKey(preset, byokKey);
        return preset.Protocol == AiProtocol.Gemini
            ? await ListGeminiModelsAsync(preset, key, cancellationToken).ConfigureAwait(false)
            : await ListOpenAiModelsAsync(preset, key, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<string>> ListGeminiModelsAsync(AiProviderPreset preset, string key, CancellationToken cancellationToken)
    {
        var all = new List<string>();
        string? pageToken = null;
        for (int page = 0; page < ModelListMaxPages; page++)
        {
            string url = preset.BaseUrl.TrimEnd('/') + "/models?pageSize=1000";
            if (!string.IsNullOrEmpty(pageToken)) url += "&pageToken=" + Uri.EscapeDataString(pageToken);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("x-goog-api-key", key);
            (int status, byte[] body) = await SendAsync(request, ModelListMaxResponseBytes, cancellationToken, ModelListTimeoutSeconds).ConfigureAwait(false);
            if (status != 200) throw MapGeminiError(status, body);
            try
            {
                List<string> ids = AiModelList.ParseGemini(FirebaseHttp.DecodeUtf8(body), out string? next);
                all.AddRange(ids);
                pageToken = next;
            }
            catch (JsonException ex)
            {
                throw new AiException(AiError.ProviderError, "The provider returned an invalid model list.", ex);
            }
            if (string.IsNullOrEmpty(pageToken)) break;
        }
        return AiModelList.Clean(all);
    }

    private async Task<IReadOnlyList<string>> ListOpenAiModelsAsync(AiProviderPreset preset, string key, CancellationToken cancellationToken)
    {
        string url = preset.BaseUrl.TrimEnd('/') + "/models";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (key.Length > 0) request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
        (int status, byte[] body) = await SendAsync(request, ModelListMaxResponseBytes, cancellationToken, ModelListTimeoutSeconds).ConfigureAwait(false);
        if (status is 404 or 405)
            throw new AiException(AiError.ModelListUnavailable, "The provider does not expose a model list.");
        if (status != 200) throw MapOpenAiError(status, body);
        try
        {
            return AiModelList.ParseOpenAi(FirebaseHttp.DecodeUtf8(body));
        }
        catch (JsonException ex)
        {
            throw new AiException(AiError.ProviderError, "The provider returned an invalid model list.", ex);
        }
    }

    private static string ResolveKey(AiProviderPreset preset, string? storedKey)
    {
        // Providers that need no key (Ollama) never receive an Authorization header, even if a
        // stored key happens to be passed in. Custom providers accept an optional key and send it
        // when stored.
        if (!preset.RequiresKey && !preset.IsCustom) return string.Empty;
        string key = ByokKeyStore.NormalizeKey(storedKey);
        if (key.Length == 0)
        {
            if (preset.RequiresKey)
                throw new AiException(AiError.MissingKey, "An API key is required for " + preset.Id + ".");
            return string.Empty;
        }
        return key;
    }

    private async Task<AiResponse> RunCloudAsync(
        AiRequest request,
        AiProviderSettings settings,
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize,
        CancellationToken cancellationToken)
    {
        if (!_config.IsConfigured)
            throw new AiException(AiError.NotConfigured, "Firebase is not configured in this build.");
        if (!_config.CloudAiAvailable)
            throw new AiException(AiError.CloudUnavailable, "The AI cloud function is not deployed for this project.");
        var body = new Dictionary<string, object?>
        {
            ["task"] = request.Task,
            ["text"] = request.Text,
            ["targetLanguage"] = request.Task == AiTasks.Translate ? (request.TargetLanguage?.Trim() ?? string.Empty) : null,
            ["tone"] = request.Task == AiTasks.Rewrite ? (request.Tone ?? AiTones.Clear) : null
        };
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(body);
        bool forceRefresh = false;
        bool appCheckResolved = false;
        string? appCheckToken = null;
        for (int attempt = 0; ; attempt++)
        {
            FirebaseSession? session;
            try
            {
                session = await authorize(forceRefresh, cancellationToken).ConfigureAwait(false);
            }
            catch (FirebaseAuthException ex)
            {
                if (ex.Code is FirebaseAuthError.Network or FirebaseAuthError.Timeout)
                    throw new AiException(AiError.Network, "Could not reach Google authentication: " + ex.Message, ex);
                throw new AiException(AiError.AuthRequired, "Google sign-in is required: " + ex.Message, ex);
            }
            if (session is null) throw new AiException(AiError.AuthRequired, "Google sign-in is required.");
            if (!appCheckResolved)
            {
                appCheckToken = await GetAppCheckTokenAsync(false, cancellationToken).ConfigureAwait(false);
                appCheckResolved = true;
            }
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, _config.FunctionsUrl)
            {
                Content = new ByteArrayContent(payload)
            };
            httpRequest.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            httpRequest.Headers.TryAddWithoutValidation("Authorization", "Bearer " + session.IdToken);
            if (appCheckToken is not null) httpRequest.Headers.TryAddWithoutValidation("X-Firebase-AppCheck", appCheckToken);
            (int status, byte[] responseBody) = await SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
            if (status == 401 && attempt == 0)
            {
                string reason = (FirebaseHttp.TryReadError(responseBody) ?? string.Empty).ToLowerInvariant();
                if (reason.Contains("app_check") || reason.Contains("app check") || reason.Contains("appcheck"))
                {
                    appCheckToken = await GetAppCheckTokenAsync(true, cancellationToken).ConfigureAwait(false);
                    if (appCheckToken is null)
                        throw new AiException(AiError.AppCheckFailed, "Firebase App Check is required by the cloud function; configure App Check for this build.");
                    appCheckResolved = true;
                    continue;
                }
                forceRefresh = true;
                continue;
            }
            if (status != 200) throw MapCloudError(status, responseBody);
            try
            {
                using JsonDocument doc = JsonDocument.Parse(responseBody);
                JsonElement root = doc.RootElement;
                string text = root.TryGetProperty("text", out JsonElement textEl) && textEl.ValueKind == JsonValueKind.String
                    ? textEl.GetString() ?? string.Empty : string.Empty;
                string model = root.TryGetProperty("model", out JsonElement modelEl) && modelEl.ValueKind == JsonValueKind.String
                    ? modelEl.GetString() ?? string.Empty : string.Empty;
                if (string.IsNullOrWhiteSpace(text)) throw new AiException(AiError.ProviderError, "The AI service returned an empty response.");
                return new AiResponse(text.Trim(), "cloud", model);
            }
            catch (JsonException ex)
            {
                throw new AiException(AiError.ProviderError, "The AI service returned an invalid response.", ex);
            }
        }
    }

    private async Task<AiResponse> SendGeminiAsync(
        AiProviderPreset preset,
        string model,
        string key,
        string system,
        string user,
        byte[]? image,
        CancellationToken cancellationToken)
    {
        byte[] payload = BuildGeminiPayload(system, user, image);
        string url = preset.BaseUrl.TrimEnd('/') + "/models/" + Uri.EscapeDataString(model) + ":generateContent";
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new ByteArrayContent(payload)
        };
        httpRequest.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        httpRequest.Headers.TryAddWithoutValidation("x-goog-api-key", key);
        (int status, byte[] responseBody) = await SendAsync(httpRequest, MaxResponseBytes, cancellationToken, TimeoutFor(preset)).ConfigureAwait(false);
        if (status != 200) throw MapGeminiError(status, responseBody);
        return ParseGeminiResponse(responseBody, preset.Id, model);
    }

    private static byte[] BuildGeminiPayload(string system, string user, byte[]? image)
    {
        object[] parts = image is null
            ? new object[] { new Dictionary<string, object?> { ["text"] = user } }
            : new object[]
            {
                new Dictionary<string, object?> { ["text"] = user },
                new Dictionary<string, object?>
                {
                    ["inlineData"] = new Dictionary<string, object?>
                    {
                        ["mimeType"] = "image/png",
                        ["data"] = Convert.ToBase64String(image)
                    }
                }
            };
        var body = new Dictionary<string, object?>
        {
            ["systemInstruction"] = new Dictionary<string, object?>
            {
                ["parts"] = new[] { new Dictionary<string, object?> { ["text"] = system } }
            },
            ["contents"] = new object[]
            {
                new Dictionary<string, object?>
                {
                    ["role"] = "user",
                    ["parts"] = parts
                }
            },
            ["generationConfig"] = new Dictionary<string, object?> { ["temperature"] = 0.2 }
        };
        return JsonSerializer.SerializeToUtf8Bytes(body);
    }

    private static AiResponse ParseGeminiResponse(byte[] responseBody, string providerId, string model)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(responseBody);
            JsonElement root = doc.RootElement;
            if (root.TryGetProperty("promptFeedback", out JsonElement feedback) && feedback.ValueKind == JsonValueKind.Object &&
                feedback.TryGetProperty("blockReason", out JsonElement block) && block.ValueKind == JsonValueKind.String)
            {
                string reason = block.GetString() ?? string.Empty;
                if (reason.Length > 100) reason = reason[..100];
                throw new AiException(AiError.ProviderError, "The AI service blocked the request: " + reason);
            }
            string text = ExtractGeminiText(root);
            if (string.IsNullOrWhiteSpace(text)) throw new AiException(AiError.ProviderError, "The AI service returned an empty response.");
            string usedModel = root.TryGetProperty("modelVersion", out JsonElement mv) && mv.ValueKind == JsonValueKind.String
                ? mv.GetString() ?? model : model;
            return new AiResponse(text.Trim(), providerId, usedModel);
        }
        catch (JsonException ex)
        {
            throw new AiException(AiError.ProviderError, "The AI service returned an invalid response.", ex);
        }
    }

    /// <summary>
    /// Calls the Firebase AI Logic proxy (Gemini Developer API backend): the same fixed endpoint the
    /// official Firebase AI Logic SDKs use, authenticated with the signed-in user's Firebase ID
    /// token and the project's public web API key, so no secret is stored on the device.
    /// AI Logic is App Check enforced; when the build carries the web app's debug token it is
    /// exchanged for a short-lived App Check token and sent in X-Firebase-AppCheck.
    /// </summary>
    private async Task<AiResponse> SendFirebaseAiAsync(
        AiProviderPreset preset,
        string model,
        string system,
        string user,
        byte[]? image,
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize,
        CancellationToken cancellationToken)
    {
        if (!_config.IsConfigured)
            throw new AiException(AiError.NotConfigured, "Firebase is not configured in this build.");
        byte[] payload = BuildGeminiPayload(system, user, image);
        string url = preset.BaseUrl.TrimEnd('/') + "/projects/" + Uri.EscapeDataString(_config.ProjectId)
                   + "/models/" + Uri.EscapeDataString(model) + ":generateContent";
        // The App Check exchange is only needed once a signed-in session exists; doing it before
        // the session check would delay the "sign in required" error behind a network round-trip.
        string? appCheckToken = null;
        bool appCheckResolved = false;
        bool forceRefresh = false;
        for (int attempt = 0; ; attempt++)
        {
            FirebaseSession? session;
            try
            {
                session = await authorize(forceRefresh, cancellationToken).ConfigureAwait(false);
            }
            catch (FirebaseAuthException ex)
            {
                if (ex.Code is FirebaseAuthError.Network or FirebaseAuthError.Timeout)
                    throw new AiException(AiError.Network, "Could not reach Google authentication: " + ex.Message, ex);
                throw new AiException(AiError.AuthRequired, "Google sign-in is required: " + ex.Message, ex);
            }
            if (session is null) throw new AiException(AiError.AuthRequired, "Google sign-in is required.");
            if (!appCheckResolved)
            {
                appCheckToken = await GetAppCheckTokenAsync(false, cancellationToken).ConfigureAwait(false);
                appCheckResolved = true;
            }
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new ByteArrayContent(payload)
            };
            httpRequest.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            httpRequest.Headers.TryAddWithoutValidation("x-goog-api-key", _config.ApiKey);
            httpRequest.Headers.TryAddWithoutValidation("Authorization", "Firebase " + session.IdToken);
            if (appCheckToken is not null) httpRequest.Headers.TryAddWithoutValidation("X-Firebase-AppCheck", appCheckToken);
            (int status, byte[] responseBody) = await SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
            if (status == 401 && attempt == 0)
            {
                string reason = (FirebaseHttp.TryReadError(responseBody) ?? string.Empty).ToLowerInvariant();
                if (reason.Contains("app check") || reason.Contains("appcheck"))
                {
                    // The cached App Check token was rejected (expired or revoked): exchange again once.
                    appCheckToken = await GetAppCheckTokenAsync(true, cancellationToken).ConfigureAwait(false);
                    continue;
                }
                forceRefresh = true;
                continue;
            }
            if (status != 200) throw MapFirebaseAiError(status, responseBody);
            return ParseGeminiResponse(responseBody, preset.Id, model);
        }
    }

    /// <summary>
    /// Exchanges the build's registered App Check debug token for an App Check token
    /// (POST content-firebaseappcheck.googleapis.com/v1/projects/{number}/apps/{appId}:exchangeDebugToken?key=API_KEY,
    /// body {"debug_token": "..."}); the result is cached until half its TTL. Returns null when the
    /// build has no App Check configuration.
    /// </summary>
    private async Task<string?> GetAppCheckTokenAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        if (!_config.AppCheckConfigured) return null;
        string projectNumber = _config.AppCheckProjectNumber;
        if (projectNumber.Length == 0) return null;
        if (!forceRefresh && _appCheckToken is not null && DateTime.UtcNow < _appCheckRefreshAtUtc)
            return _appCheckToken;
        await _appCheckLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!forceRefresh && _appCheckToken is not null && DateTime.UtcNow < _appCheckRefreshAtUtc)
                return _appCheckToken;
            string url = AppCheckBaseUrl + "/projects/" + projectNumber + "/apps/" + _config.AppCheckAppId
                       + ":exchangeDebugToken?key=" + Uri.EscapeDataString(_config.ApiKey);
            byte[] body = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object?> { ["debug_token"] = _config.AppCheckDebugToken });
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new ByteArrayContent(body) };
            request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            (int status, byte[] responseBody) = await SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (status != 200)
            {
                _appCheckToken = null;
                _appCheckRefreshAtUtc = DateTime.MinValue;
                throw new AiException(AiError.AppCheckFailed, "App Check token exchange failed (" + status + "): " + ErrorText(responseBody, status));
            }
            try
            {
                using JsonDocument doc = JsonDocument.Parse(responseBody);
                JsonElement root = doc.RootElement;
                string token = root.TryGetProperty("token", out JsonElement tokenEl) && tokenEl.ValueKind == JsonValueKind.String
                    ? tokenEl.GetString() ?? string.Empty : string.Empty;
                if (string.IsNullOrWhiteSpace(token))
                    throw new AiException(AiError.AppCheckFailed, "The App Check token exchange returned an empty token.");
                int ttl = root.TryGetProperty("ttl", out JsonElement ttlEl) && ttlEl.ValueKind == JsonValueKind.String
                    ? ParseAppCheckTtlSeconds(ttlEl.GetString()) : AppCheckDefaultTtlSeconds;
                int refreshSeconds = Math.Clamp(ttl / 2, 60, 3000);
                _appCheckToken = token;
                _appCheckRefreshAtUtc = DateTime.UtcNow.AddSeconds(refreshSeconds);
                return token;
            }
            catch (JsonException ex)
            {
                throw new AiException(AiError.AppCheckFailed, "The App Check token exchange returned an invalid response.", ex);
            }
        }
        finally
        {
            _appCheckLock.Release();
        }
    }

    private static int ParseAppCheckTtlSeconds(string? ttl)
    {
        if (string.IsNullOrWhiteSpace(ttl)) return AppCheckDefaultTtlSeconds;
        string clean = ttl.Trim();
        if (clean.EndsWith('s')) clean = clean[..^1];
        return double.TryParse(clean, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double seconds)
               && seconds >= 30 && seconds <= 86400
            ? (int)seconds
            : AppCheckDefaultTtlSeconds;
    }

    private async Task<AiResponse> SendOpenAiAsync(
        AiProviderPreset preset,
        string model,
        string key,
        string system,
        string user,
        byte[]? image,
        CancellationToken cancellationToken)
    {
        string? imageDataUrl = image is null ? null : "data:image/png;base64," + Convert.ToBase64String(image);
        // Local Ollama models that support thinking can spend tens of seconds reasoning before the
        // answer; "none" turns that off (Ollama's OpenAI-compatible endpoint accepts it). Older
        // servers that reject a compatibility field get one retry without it.
        bool disableReasoning = string.Equals(preset.Id, "ollama", StringComparison.OrdinalIgnoreCase);
        bool imageAsString = false;
        bool mergeSystem = false;
        string url = preset.BaseUrl.TrimEnd('/') + "/chat/completions";
        while (true)
        {
            object userContent = BuildOpenAiUserContent(user, imageDataUrl, imageAsString, mergeSystem ? system : null);
            object messages = mergeSystem
                ? new object[]
                {
                    new Dictionary<string, object?> { ["role"] = "user", ["content"] = userContent }
                }
                : new object[]
                {
                    new Dictionary<string, object?> { ["role"] = "system", ["content"] = system },
                    new Dictionary<string, object?> { ["role"] = "user", ["content"] = userContent }
                };
            // No temperature/max_tokens on purpose: several OpenAI-compatible models and providers
            // reject them, and the default sampling is fine for translation/cleanup tasks.
            var body = new Dictionary<string, object?>
            {
                ["model"] = model,
                ["messages"] = messages
            };
            if (disableReasoning) body["reasoning_effort"] = "none";
            byte[] payload = JsonSerializer.SerializeToUtf8Bytes(body);
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new ByteArrayContent(payload)
            };
            httpRequest.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            if (key.Length > 0) httpRequest.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
            (int status, byte[] responseBody) = await SendAsync(httpRequest, MaxResponseBytes, cancellationToken, TimeoutFor(preset)).ConfigureAwait(false);
            if (status is 400 or 422)
            {
                string rejection = (FirebaseHttp.TryReadError(responseBody) ?? string.Empty).ToLowerInvariant();
                if (disableReasoning && (rejection.Contains("reasoning_effort") || rejection.Contains("reasoning effort")))
                {
                    disableReasoning = false;
                    continue;
                }
                if (imageDataUrl is not null && !imageAsString && ImageUrlNeedsString(rejection))
                {
                    imageAsString = true;
                    continue;
                }
                if (!mergeSystem && SystemRoleRejected(rejection))
                {
                    mergeSystem = true;
                    continue;
                }
            }
            if (status != 200) throw MapOpenAiError(status, responseBody, image is not null);
            try
            {
                using JsonDocument doc = JsonDocument.Parse(responseBody);
                JsonElement root = doc.RootElement;
                string text = ExtractOpenAiText(root);
                if (string.IsNullOrWhiteSpace(text)) throw new AiException(AiError.ProviderError, "The AI service returned an empty response.");
                string usedModel = root.TryGetProperty("model", out JsonElement modelEl) && modelEl.ValueKind == JsonValueKind.String
                    ? modelEl.GetString() ?? model : model;
                return new AiResponse(text.Trim(), preset.Id, usedModel);
            }
            catch (JsonException ex)
            {
                throw new AiException(AiError.ProviderError, "The AI service returned an invalid response.", ex);
            }
        }
    }

    private static object BuildOpenAiUserContent(string user, string? imageDataUrl, bool imageAsString, string? mergedSystem)
    {
        string text = mergedSystem is null ? user : mergedSystem + "\n\n" + user;
        if (imageDataUrl is null) return text;
        return new object[]
        {
            new Dictionary<string, object?> { ["type"] = "text", ["text"] = text },
            new Dictionary<string, object?>
            {
                ["type"] = "image_url",
                // Most providers expect {"url": "..."}; Mistral-style endpoints expect the data URL
                // string itself. Retry with the string form when the provider rejects the object.
                ["image_url"] = imageAsString
                    ? (object)imageDataUrl
                    : new Dictionary<string, object?> { ["url"] = imageDataUrl }
            }
        };
    }

    private static bool ImageUrlNeedsString(string lower) =>
        (lower.Contains("image_url") || lower.Contains("image url")) &&
        (lower.Contains("must be a string") || lower.Contains("expected a value of type 'string'") ||
         lower.Contains("expected a string") || lower.Contains("expected string") || lower.Contains("not a string"));

    private static bool SystemRoleRejected(string lower) =>
        lower.Contains("system") && (lower.Contains("role") || lower.Contains("message")) &&
        (lower.Contains("not supported") || lower.Contains("unsupported") || lower.Contains("not allowed") || lower.Contains("invalid"));

    private static string ExtractGeminiText(JsonElement root)
    {
        var builder = new StringBuilder();
        if (!root.TryGetProperty("candidates", out JsonElement candidates) || candidates.ValueKind != JsonValueKind.Array)
            return string.Empty;
        foreach (JsonElement candidate in candidates.EnumerateArray())
        {
            if (candidate.ValueKind != JsonValueKind.Object) continue;
            if (!candidate.TryGetProperty("content", out JsonElement content) || content.ValueKind != JsonValueKind.Object) continue;
            if (!content.TryGetProperty("parts", out JsonElement parts) || parts.ValueKind != JsonValueKind.Array) continue;
            foreach (JsonElement part in parts.EnumerateArray())
            {
                if (part.ValueKind != JsonValueKind.Object || !part.TryGetProperty("text", out JsonElement text) || text.ValueKind != JsonValueKind.String)
                    continue;
                // Thinking models return their reasoning in parts flagged thought:true; only the answer
                // parts belong to the user-visible response.
                if (part.TryGetProperty("thought", out JsonElement thought) && thought.ValueKind == JsonValueKind.True) continue;
                builder.Append(text.GetString());
            }
            break;
        }
        return builder.ToString();
    }

    private static string ExtractOpenAiText(JsonElement root)
    {
        if (!root.TryGetProperty("choices", out JsonElement choices) || choices.ValueKind != JsonValueKind.Array)
            return string.Empty;
        foreach (JsonElement choice in choices.EnumerateArray())
        {
            if (choice.ValueKind != JsonValueKind.Object) continue;
            if (!choice.TryGetProperty("message", out JsonElement message) || message.ValueKind != JsonValueKind.Object) continue;
            if (!message.TryGetProperty("content", out JsonElement content)) continue;
            if (content.ValueKind == JsonValueKind.String) return content.GetString() ?? string.Empty;
            if (content.ValueKind == JsonValueKind.Array)
            {
                var builder = new StringBuilder();
                foreach (JsonElement part in content.EnumerateArray())
                {
                    if (part.ValueKind == JsonValueKind.Object && part.TryGetProperty("text", out JsonElement text) && text.ValueKind == JsonValueKind.String)
                        builder.Append(text.GetString());
                }
                return builder.ToString();
            }
            return string.Empty;
        }
        return string.Empty;
    }

    private static string ErrorText(byte[] body, int status)
    {
        string message = FirebaseHttp.TryReadError(body) ?? ("HTTP " + status);
        return message.Length > 300 ? message[..300] : message;
    }

    private static AiException MapCloudError(int status, byte[] body)
    {
        string message = ErrorText(body, status);
        string lower = message.ToLowerInvariant();
        if (status == 401 && (lower.Contains("app_check") || lower.Contains("app check") || lower.Contains("appcheck")))
            return new AiException(AiError.AppCheckFailed, "Firebase App Check rejected the AI request: " + message, providerMessage: message);
        return status switch
        {
            400 or 422 => new AiException(AiError.ProviderRejected, "The AI request was rejected: " + message, providerMessage: message),
            401 => new AiException(AiError.AuthRequired, "Google sign-in is required."),
            403 => new AiException(AiError.ProviderError, "The AI service denied the request: " + message),
            404 => new AiException(AiError.CloudUnavailable, "The AI cloud function is not deployed for this project."),
            429 => new AiException(AiError.QuotaExceeded, "Daily AI quota reached; try again later."),
            500 or 502 or 503 or 504 => new AiException(AiError.ProviderUnavailable, "The AI service is busy; try again later."),
            _ => new AiException(AiError.ProviderError, "The AI service failed: " + message)
        };
    }

    private static AiException MapFirebaseAiError(int status, byte[] body)
    {
        string message = ErrorText(body, status);
        string lower = (message + " " + Encoding.UTF8.GetString(body)).ToLowerInvariant();
        if (status == 429)
            return new AiException(AiError.QuotaExceeded, "The free AI quota is used up; try again later or use a personal key.");
        if (lower.Contains("app check") || lower.Contains("appcheck"))
            return new AiException(AiError.AppCheckFailed, "App Check rejected the AI request: " + message);
        if (status == 403 && (lower.Contains("service_disabled") || lower.Contains("permission denied on the service") ||
                              lower.Contains("has not been used in project") || lower.Contains("service disabled")))
            return new AiException(AiError.ServiceNotEnabled, "Firebase AI Logic is not enabled for this project.");
        if (lower.Contains("user location is not supported") || lower.Contains("country is not supported") ||
            lower.Contains("not available in your country") || lower.Contains("location is not supported") ||
            lower.Contains("territory is not supported"))
            return new AiException(AiError.RegionBlocked, "Gemini is not available in this region: " + message);
        if (status == 400 && (lower.Contains("image") || lower.Contains("inline")) &&
            (lower.Contains("not supported") || lower.Contains("does not support") || lower.Contains("unsupported")))
            return new AiException(AiError.VisionUnsupported, "This Gemini model does not accept images.");
        return status switch
        {
            400 or 422 => new AiException(AiError.ProviderRejected, "The AI request was rejected: " + message, providerMessage: message),
            401 => new AiException(AiError.AuthRequired, "Google sign-in is required."),
            403 => new AiException(AiError.AuthRequired, "Google sign-in or access is required: " + message),
            404 => new AiException(AiError.ModelNotFound, "The model was not found: " + message),
            500 or 502 or 503 or 504 => new AiException(AiError.ProviderUnavailable, "The AI service is busy; try again later."),
            _ => new AiException(AiError.ProviderError, "The AI service failed: " + message)
        };
    }

    private static AiException MapGeminiError(int status, byte[] body)
    {
        string message = ErrorText(body, status);
        string lower = message.ToLowerInvariant();
        if (lower.Contains("api_key_invalid") || lower.Contains("api key not valid") || lower.Contains("api key expired"))
            return new AiException(AiError.MissingKey, "The API key is invalid or not authorized.");
        if (lower.Contains("location") || lower.Contains("region") || lower.Contains("country is not supported") ||
            lower.Contains("territory") || lower.Contains("not available in your country"))
            return new AiException(AiError.RegionBlocked, "Gemini is not available in this region: " + message);
        if (status == 400 && (lower.Contains("image") || lower.Contains("inline")) &&
            (lower.Contains("not supported") || lower.Contains("does not support") || lower.Contains("unsupported")))
            return new AiException(AiError.VisionUnsupported, "This Gemini model does not accept images.");
        return status switch
        {
            400 or 422 => new AiException(AiError.ProviderRejected, "The provider rejected the request: " + message, providerMessage: message),
            401 or 403 => new AiException(AiError.MissingKey, "The API key is invalid or not authorized."),
            404 => new AiException(AiError.ModelNotFound, "The model was not found: " + message),
            429 => new AiException(AiError.QuotaExceeded, "Provider quota or rate limit reached; try again later."),
            500 or 502 or 503 or 504 => new AiException(AiError.ProviderUnavailable, "The provider is unavailable or busy; try again later."),
            _ => new AiException(AiError.ProviderError, "Gemini failed: " + message)
        };
    }

    private static readonly Regex RegionWordPattern = new(
        @"\b(region|country|location|territory)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static AiException MapOpenAiError(int status, byte[] body, bool hadImage = false)
    {
        string message = ErrorText(body, status);
        // Text heuristics run on the provider's human message; the raw body is only used for
        // structural codes. This avoids "allocation" matching "location" or JSON keys
        // ("type":"invalid_request_error") overriding the actual message.
        string lower = message.ToLowerInvariant();
        string rawLower = Encoding.UTF8.GetString(body).ToLowerInvariant();
        if (RegionWordPattern.IsMatch(lower))
            return new AiException(AiError.RegionBlocked, "The provider is not available in this region: " + message, providerMessage: message);
        if (status == 401 || lower.Contains("invalid api key") || lower.Contains("incorrect api key") ||
            lower.Contains("invalid_api_key") || lower.Contains("api_key_invalid") || lower.Contains("api key is invalid") ||
            lower.Contains("api key not valid") || lower.Contains("api key missing") || lower.Contains("api key expired") ||
            lower.Contains("unauthorized") || lower.Contains("authentication") ||
            (lower.Contains("api key") && (lower.Contains("invalid") || lower.Contains("missing") || lower.Contains("expired") || lower.Contains("not authorized") || lower.Contains("not valid"))))
            return new AiException(AiError.MissingKey, "The API key is invalid or not authorized.", providerMessage: message);
        // Rate limits and billing/entitlement errors carry the useful detail; "api key quota exceeded"
        // must not be classified as an invalid key above.
        bool billingOrPlan = lower.Contains("insufficient credit") || lower.Contains("insufficient balance") ||
            lower.Contains("billing") || lower.Contains("payment required") || lower.Contains("entitlement") ||
            lower.Contains("subscription") || lower.Contains("credit balance") || lower.Contains("no credits");
        if (status == 402 || status == 429 || billingOrPlan || lower.Contains("rate limit") || lower.Contains("rate_limit") ||
            lower.Contains("too many requests") || lower.Contains("tokens per minute") || lower.Contains("requests per minute") ||
            lower.Contains("tpm") || lower.Contains("rpm") || lower.Contains("quota"))
            return new AiException(AiError.QuotaExceeded, "Provider quota or rate limit reached; try again later.", providerMessage: message);
        if (status == 413 || lower.Contains("context length") || lower.Contains("context_length") || lower.Contains("context window") ||
            lower.Contains("maximum context") || lower.Contains("too many tokens") || lower.Contains("reduce the length") ||
            lower.Contains("request too large") || lower.Contains("request size") || lower.Contains("max_tokens") ||
            lower.Contains("maximum number of tokens"))
            return new AiException(AiError.InputTooLong, "The request is too long for this model: " + message, providerMessage: message);
        if (hadImage)
        {
            // A vision request rejected as invalid content: the selected model is not multimodal.
            if (lower.Contains("image") || lower.Contains("vision") || lower.Contains("image_url") || lower.Contains("multimodal") ||
                lower.Contains("must be a string") || lower.Contains("expected a value of type 'string'") ||
                lower.Contains("invalid content") || lower.Contains("content type"))
            {
                if (lower.Contains("support") || lower.Contains("not allowed") || lower.Contains("invalid content") ||
                    lower.Contains("does not accept") || lower.Contains("unsupported") || lower.Contains("must be a string") ||
                    lower.Contains("expected a value of type") || lower.Contains("content type") || lower.Contains("only"))
                    return new AiException(AiError.VisionUnsupported, "This model does not accept images.", providerMessage: message);
            }
        }
        else if ((lower.Contains("image") || lower.Contains("vision") || lower.Contains("image_url")) &&
                 (lower.Contains("support") || lower.Contains("not allowed") || lower.Contains("invalid content") ||
                  lower.Contains("does not accept") || lower.Contains("unsupported")))
        {
            return new AiException(AiError.VisionUnsupported, "This model does not accept images.", providerMessage: message);
        }
        // A rejected system role is a request compatibility issue, not a missing model.
        if (SystemRoleRejected(lower))
            return new AiException(AiError.ProviderRejected, "The provider rejected the request: " + message, providerMessage: message);
        bool explicitModelMissing = lower.Contains("model_not_found") || lower.Contains("model not found") ||
            lower.Contains("model not exist") || lower.Contains("unknown model") || lower.Contains("no such model") ||
            lower.Contains("not a valid model") || lower.Contains("invalid model") ||
            rawLower.Contains("model_not_found") || rawLower.Contains("model_not_exist") ||
            rawLower.Contains("model_decommissioned");
        bool mentionsModel = lower.Contains("model");
        if (explicitModelMissing || (mentionsModel && (lower.Contains("not found") || lower.Contains("does not exist") ||
                              lower.Contains("unknown") || lower.Contains("not supported") || lower.Contains("not available") ||
                              lower.Contains("no longer") || lower.Contains("decommission") || lower.Contains("deprecat") ||
                              lower.Contains("retir") || lower.Contains("sunset") || lower.Contains("invalid") ||
                              lower.Contains("access") || lower.Contains("enterprise") || lower.Contains("not allowed") ||
                              lower.Contains("unavailable") || lower.Contains("disabled"))))
            return new AiException(AiError.ModelNotFound, "The model was not found: " + message, providerMessage: message);
        return status switch
        {
            400 or 422 => new AiException(AiError.ProviderRejected, "The provider rejected the request: " + message, providerMessage: message),
            401 or 403 => new AiException(AiError.MissingKey, "The API key is invalid or not authorized.", providerMessage: message),
            404 => new AiException(AiError.ModelNotFound, "The model was not found: " + message, providerMessage: message),
            429 => new AiException(AiError.QuotaExceeded, "Provider quota or rate limit reached; try again later.", providerMessage: message),
            500 or 502 or 503 or 504 => new AiException(AiError.ProviderUnavailable, "The provider is unavailable or busy; try again later.", providerMessage: message),
            _ => new AiException(AiError.ProviderError, "The AI provider failed: " + message, providerMessage: message)
        };
    }

    private static bool LooksLikePng(byte[] bytes)
    {
        if (bytes.Length < 8) return false;
        ReadOnlySpan<byte> signature = stackalloc byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        return bytes.AsSpan(0, 8).SequenceEqual(signature);
    }

    private Task<(int Status, byte[] Body)> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        SendAsync(request, MaxResponseBytes, cancellationToken, TimeoutSeconds);

    /// <summary>
    /// Per-request timeout (cloud 45 s, keyed BYOK 90 s, local Ollama 180 s) applied with a linked token.
    /// An external cancellation still surfaces as OperationCanceledException; only our own timeout maps
    /// to <see cref="AiError.Timeout"/>.
    /// </summary>
    private async Task<(int Status, byte[] Body)> SendAsync(HttpRequestMessage request, int maxBytes, CancellationToken cancellationToken, int timeoutSeconds = TimeoutSeconds)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, timeoutSeconds)));
        try
        {
            return await FirebaseHttp.SendAsync(_http, request, maxBytes, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            throw new AiException(AiError.Timeout, "The AI request timed out.", ex);
        }
        catch (HttpRequestException ex) when (ex.InnerException is TimeoutException)
        {
            throw new AiException(AiError.Timeout, "The AI request timed out.", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new AiException(AiError.Network, "Could not reach the AI service: " + ex.Message, ex);
        }
        catch (InvalidDataException ex)
        {
            throw new AiException(AiError.ProviderError, "The AI response was too large.", ex);
        }
    }

    private static int TimeoutFor(AiProviderPreset preset) =>
        preset.Id == "ollama" ? OllamaTimeoutSeconds
        : preset.Protocol == AiProtocol.FirebaseAi ? TimeoutSeconds
        : ByokTimeoutSeconds;
}
