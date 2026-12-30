using System.Globalization;
using System.Text;
using System.Text.Json;

namespace TypeFlow.Core;

public sealed class FirebaseApiException : Exception
{
    public int StatusCode { get; }
    public string? Status { get; }
    public FirebaseApiException(int statusCode, string? status, string message) : base(message)
    {
        StatusCode = statusCode;
        Status = status;
    }
}

public sealed record FirestoreDocument(string Name, Dictionary<string, object?> Fields, string? UpdateTime);

public sealed class FirestoreWrite
{
    public string? UpdatePath { get; private init; }
    public Dictionary<string, object?>? Fields { get; private init; }
    public string? DeletePath { get; private init; }
    public bool MustNotExist { get; private init; }
    public string? UpdateTimePrecondition { get; private init; }

    public static FirestoreWrite Update(string path, Dictionary<string, object?> fields, string? updateTimePrecondition = null) =>
        new() { UpdatePath = path, Fields = fields, UpdateTimePrecondition = updateTimePrecondition };

    public static FirestoreWrite Create(string path, Dictionary<string, object?> fields) =>
        new() { UpdatePath = path, Fields = fields, MustNotExist = true };

    public static FirestoreWrite Delete(string path) => new() { DeletePath = path };
}

public sealed record FirestoreCommitResult(string? CommitTime, IReadOnlyList<string?> UpdateTimes);

/// <summary>Encodes/decodes Firestore REST "Value" objects without any Firebase SDK dependency.</summary>
public static class FirestoreValues
{
    public static Dictionary<string, object?> EncodeFields(IReadOnlyDictionary<string, object?>? fields)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (fields is null) return result;
        foreach (KeyValuePair<string, object?> pair in fields)
            result[pair.Key] = Encode(pair.Value);
        return result;
    }

    public static object Encode(object? value)
    {
        switch (value)
        {
            case null: return new Dictionary<string, object?> { ["nullValue"] = null };
            case string s: return new Dictionary<string, object?> { ["stringValue"] = s };
            case bool b: return new Dictionary<string, object?> { ["booleanValue"] = b };
            case int i: return new Dictionary<string, object?> { ["integerValue"] = i.ToString(CultureInfo.InvariantCulture) };
            case long l: return new Dictionary<string, object?> { ["integerValue"] = l.ToString(CultureInfo.InvariantCulture) };
            case double d: return new Dictionary<string, object?> { ["doubleValue"] = d };
            case IReadOnlyDictionary<string, object?> map:
                return new Dictionary<string, object?> { ["mapValue"] = new Dictionary<string, object?> { ["fields"] = EncodeFields(map) } };
            case IEnumerable<object?> list:
                return new Dictionary<string, object?>
                {
                    ["arrayValue"] = new Dictionary<string, object?> { ["values"] = list.Select(Encode).ToList() }
                };
            default:
                throw new ArgumentException("Unsupported Firestore value type: " + value.GetType().Name);
        }
    }

    public static Dictionary<string, object?> DecodeFields(JsonElement element)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (element.ValueKind != JsonValueKind.Object) return result;
        foreach (JsonProperty property in element.EnumerateObject())
            result[property.Name] = Decode(property.Value);
        return result;
    }

    public static object? Decode(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        if (element.TryGetProperty("stringValue", out JsonElement s) && s.ValueKind == JsonValueKind.String)
            return s.GetString();
        if (element.TryGetProperty("integerValue", out JsonElement i))
            return long.TryParse(i.ValueKind == JsonValueKind.String ? i.GetString() : i.GetRawText(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long l) ? l : 0L;
        if (element.TryGetProperty("doubleValue", out JsonElement d))
        {
            if (d.ValueKind == JsonValueKind.Number) return d.GetDouble();
            if (d.ValueKind == JsonValueKind.String && double.TryParse(d.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double dv)) return dv;
            return 0d;
        }
        if (element.TryGetProperty("booleanValue", out JsonElement b) && (b.ValueKind == JsonValueKind.True || b.ValueKind == JsonValueKind.False))
            return b.GetBoolean();
        if (element.TryGetProperty("timestampValue", out JsonElement t) && t.ValueKind == JsonValueKind.String)
            return t.GetString();
        if (element.TryGetProperty("nullValue", out _)) return null;
        if (element.TryGetProperty("mapValue", out JsonElement map) && map.ValueKind == JsonValueKind.Object)
        {
            return map.TryGetProperty("fields", out JsonElement fields) ? DecodeFields(fields) : new Dictionary<string, object?>();
        }
        if (element.TryGetProperty("arrayValue", out JsonElement array) && array.ValueKind == JsonValueKind.Object)
        {
            var list = new List<object?>();
            if (array.TryGetProperty("values", out JsonElement values) && values.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in values.EnumerateArray()) list.Add(Decode(item));
            }
            return list;
        }
        return null;
    }

    public static string? String(IDictionary<string, object?> fields, string key) =>
        fields.TryGetValue(key, out object? value) && value is string s ? s : null;

    public static long Long(IDictionary<string, object?> fields, string key) =>
        fields.TryGetValue(key, out object? value) && value is long l ? l : value is int i ? i : 0L;

    public static bool Bool(IDictionary<string, object?> fields, string key) =>
        fields.TryGetValue(key, out object? value) && value is bool b && b;
}

/// <summary>Minimal Cloud Firestore REST client authenticated with a Firebase ID token.</summary>
public sealed class FirestoreRestClient
{
    private const int MaxResponseBytes = 2 * 1024 * 1024;
    private const int MaxCommitBytes = 9 * 1024 * 1024;
    private const int TimeoutSeconds = 30;
    private readonly FirebaseClientConfig _config;
    private readonly HttpClient _http;
    private readonly FirebaseAppCheckProvider _appCheck;
    private readonly string _baseUrl;
    private readonly string _documentNamePrefix;

    public FirestoreRestClient(FirebaseClientConfig config, HttpMessageHandler? handler = null, FirebaseAppCheckProvider? appCheck = null)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        if (!config.IsConfigured)
            throw new ArgumentException("Firebase is not configured.", nameof(config));
        string database = "(default)";
        _documentNamePrefix = $"projects/{config.ProjectId}/databases/{database}/documents/";
        _baseUrl = $"https://firestore.googleapis.com/v1/projects/{Uri.EscapeDataString(config.ProjectId)}/databases/{database}/documents";
        _http = FirebaseHttp.CreateClient(handler, TimeSpan.FromSeconds(TimeoutSeconds));
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", FirebaseHttp.UserAgent);
        _appCheck = appCheck ?? new FirebaseAppCheckProvider(config, handler);
    }

    public async Task<FirestoreDocument?> GetDocumentAsync(string documentPath, string idToken, CancellationToken cancellationToken = default)
    {
        string clean = ValidatePath(documentPath);
        string? appCheckToken = await _appCheck.TryGetTokenAsync(false, cancellationToken).ConfigureAwait(false);
        int status;
        byte[] body;
        for (int attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _baseUrl + "/" + EscapePath(clean));
            AddAuth(request, idToken);
            if (!string.IsNullOrWhiteSpace(appCheckToken))
                request.Headers.TryAddWithoutValidation("X-Firebase-AppCheck", appCheckToken);
            (status, body) = await SendAsync(request, MaxResponseBytes, cancellationToken).ConfigureAwait(false);
            if (status == 401 && IsAppCheckRejection(body))
            {
                if (attempt == 0)
                {
                    appCheckToken = await _appCheck.TryGetTokenAsync(true, cancellationToken).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(appCheckToken)) continue;
                }
            }
            break;
        }
        if (status == 404) return null;
        if (status == 401 || status == 403 || status == 429 || status >= 500)
            throw CreateApiException(status, body);
        if (status != 200)
            throw CreateApiException(status, body);
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            string name = root.TryGetProperty("name", out JsonElement n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? string.Empty : string.Empty;
            string? updateTime = root.TryGetProperty("updateTime", out JsonElement u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
            Dictionary<string, object?> fields = root.TryGetProperty("fields", out JsonElement f)
                ? FirestoreValues.DecodeFields(f)
                : new Dictionary<string, object?>();
            return new FirestoreDocument(name, fields, updateTime);
        }
        catch (JsonException ex)
        {
            throw new FirebaseApiException(status, "INVALID_RESPONSE", "Firestore returned invalid JSON: " + ex.Message);
        }
    }

    public async Task<FirestoreCommitResult> CommitAsync(IReadOnlyList<FirestoreWrite> writes, string idToken, CancellationToken cancellationToken = default)
    {
        if (writes is null || writes.Count == 0) throw new ArgumentException("At least one write is required.", nameof(writes));
        if (writes.Count > 200) throw new ArgumentException("Too many writes in a single commit.", nameof(writes));
        var writeObjects = new List<Dictionary<string, object?>>(writes.Count);
        foreach (FirestoreWrite write in writes)
        {
            if (write.DeletePath is not null)
            {
                writeObjects.Add(new Dictionary<string, object?>
                {
                    ["delete"] = _documentNamePrefix + ValidatePath(write.DeletePath)
                });
                continue;
            }
            if (write.UpdatePath is null || write.Fields is null) throw new ArgumentException("Invalid Firestore write.");
            string path = ValidatePath(write.UpdatePath);
            var update = new Dictionary<string, object?>
            {
                ["name"] = _documentNamePrefix + path,
                ["fields"] = FirestoreValues.EncodeFields(write.Fields)
            };
            var obj = new Dictionary<string, object?> { ["update"] = update };
            if (write.MustNotExist)
                obj["currentDocument"] = new Dictionary<string, object?> { ["exists"] = false };
            else if (!string.IsNullOrWhiteSpace(write.UpdateTimePrecondition))
                // Precondition is a oneof: send either exists or updateTime, never both (live Firestore rejects the pair).
                obj["currentDocument"] = new Dictionary<string, object?>
                {
                    ["updateTime"] = write.UpdateTimePrecondition
                };
            writeObjects.Add(obj);
        }
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object?> { ["writes"] = writeObjects });
        if (payload.Length > MaxCommitBytes)
            throw new ArgumentException("The Firestore commit payload is too large.");
        string? appCheckToken = await _appCheck.TryGetTokenAsync(false, cancellationToken).ConfigureAwait(false);
        int status;
        byte[] body;
        for (int attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, _baseUrl + ":commit")
            {
                Content = new ByteArrayContent(payload)
            };
            request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            AddAuth(request, idToken);
            if (!string.IsNullOrWhiteSpace(appCheckToken))
                request.Headers.TryAddWithoutValidation("X-Firebase-AppCheck", appCheckToken);
            (status, body) = await SendAsync(request, MaxResponseBytes, cancellationToken).ConfigureAwait(false);
            if (status == 401 && IsAppCheckRejection(body))
            {
                if (attempt == 0)
                {
                    appCheckToken = await _appCheck.TryGetTokenAsync(true, cancellationToken).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(appCheckToken)) continue;
                }
            }
            break;
        }
        if (status != 200)
            throw CreateApiException(status, body);
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            string? commitTime = root.TryGetProperty("commitTime", out JsonElement c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
            var times = new List<string?>();
            if (root.TryGetProperty("writeResults", out JsonElement results) && results.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in results.EnumerateArray())
                    times.Add(item.TryGetProperty("updateTime", out JsonElement ut) && ut.ValueKind == JsonValueKind.String ? ut.GetString() : null);
            }
            return new FirestoreCommitResult(commitTime, times);
        }
        catch (JsonException ex)
        {
            throw new FirebaseApiException(status, "INVALID_RESPONSE", "Firestore returned invalid JSON: " + ex.Message);
        }
    }

    public FirebaseApiException CreateApiException(int status, byte[] body)
    {
        string? statusName = null;
        string? message = null;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out JsonElement error) && error.ValueKind == JsonValueKind.Object)
            {
                if (error.TryGetProperty("status", out JsonElement s) && s.ValueKind == JsonValueKind.String) statusName = s.GetString();
                if (error.TryGetProperty("message", out JsonElement m) && m.ValueKind == JsonValueKind.String) message = m.GetString();
            }
        }
        catch
        {
            // Non-JSON error body.
        }
        if (string.IsNullOrWhiteSpace(message)) message = FirebaseHttp.TryReadError(body) ?? ("HTTP " + status);
        if (message.Length > 300) message = message[..300];
        return new FirebaseApiException(status, statusName, message);
    }

    private static void AddAuth(HttpRequestMessage request, string idToken)
    {
        if (string.IsNullOrWhiteSpace(idToken)) throw new ArgumentException("An ID token is required.", nameof(idToken));
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + idToken);
    }

    private static bool IsAppCheckRejection(byte[] body)
    {
        string reason = (FirebaseHttp.TryReadError(body) ?? string.Empty).ToLowerInvariant();
        return reason.Contains("app check") || reason.Contains("app_check") || reason.Contains("appcheck");
    }

    private static string ValidatePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Document path is required.", nameof(path));
        string clean = path.Trim('/');
        if (clean.Length == 0 || clean.Length > 300) throw new ArgumentException("Document path is invalid.", nameof(path));
        string[] segments = clean.Split('/');
        if (segments.Length % 2 != 0) throw new ArgumentException("Firestore document path must have an even number of segments.", nameof(path));
        foreach (string segment in segments)
        {
            if (segment.Length is < 1 or > 128) throw new ArgumentException("Document path segment is invalid.", nameof(path));
            foreach (char c in segment)
            {
                if (!(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-' or '.'))
                    throw new ArgumentException("Document path contains an unsupported character.", nameof(path));
            }
            if (segment is "." or "..") throw new ArgumentException("Document path segment is invalid.", nameof(path));
        }
        return clean;
    }

    private static string EscapePath(string path) => string.Join("/", path.Split('/').Select(Uri.EscapeDataString));

    private async Task<(int Status, byte[] Body)> SendAsync(HttpRequestMessage request, int maxBytes, CancellationToken cancellationToken)
    {
        try
        {
            return await FirebaseHttp.SendAsync(_http, request, maxBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException ex)
        {
            throw new FirebaseApiException(408, "TIMEOUT", "Firestore request timed out: " + ex.Message);
        }
        catch (HttpRequestException ex)
        {
            throw new FirebaseApiException(0, "NETWORK", "Could not reach Firestore: " + ex.Message);
        }
        catch (InvalidDataException ex)
        {
            throw new FirebaseApiException(413, "RESPONSE_TOO_LARGE", ex.Message);
        }
    }
}
