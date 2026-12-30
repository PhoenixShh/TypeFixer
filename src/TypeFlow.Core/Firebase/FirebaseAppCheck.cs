using System.Net.Http;
using System.Text.Json;

namespace TypeFlow.Core;

public sealed class FirebaseAppCheckException : Exception
{
    public FirebaseAppCheckException(string message, int status = 0, Exception? inner = null) : base(message, inner)
    {
        Status = status;
    }

    public int Status { get; }
}

/// <summary>
/// Exchanges the app's registered App Check debug token for short-lived App Check tokens and caches
/// them until half their TTL. Used by Firebase AI Logic, Auth and Firestore requests.
/// </summary>
public sealed class FirebaseAppCheckProvider
{
    private const string BaseUrl = "https://content-firebaseappcheck.googleapis.com/v1";
    private const int DefaultTtlSeconds = 1800;
    private const int MaxResponseBytes = 64 * 1024;
    private const int TimeoutSeconds = 20;

    private readonly FirebaseClientConfig _config;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _token;
    private DateTime _refreshAtUtc = DateTime.MinValue;

    public FirebaseAppCheckProvider(FirebaseClientConfig config, HttpMessageHandler? handler = null)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _http = FirebaseHttp.CreateClient(handler, TimeSpan.FromSeconds(TimeoutSeconds));
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", FirebaseHttp.UserAgent);
    }

    public bool IsConfigured => _config.AppCheckConfigured && _config.AppCheckProjectNumber.Length > 0;

    /// <summary>Returns a cached/refreshed token or null when App Check is not configured for the build.</summary>
    public async Task<string?> GetTokenAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        if (!IsConfigured) return null;
        if (!forceRefresh && _token is not null && DateTime.UtcNow < _refreshAtUtc) return _token;
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!forceRefresh && _token is not null && DateTime.UtcNow < _refreshAtUtc) return _token;
            string url = BaseUrl + "/projects/" + _config.AppCheckProjectNumber + "/apps/" + _config.AppCheckAppId
                       + ":exchangeDebugToken?key=" + Uri.EscapeDataString(_config.ApiKey);
            byte[] body = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object?>
            {
                ["debug_token"] = _config.AppCheckDebugToken
            });
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new ByteArrayContent(body) };
            request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            (int status, byte[] responseBody) = await FirebaseHttp.SendAsync(_http, request, MaxResponseBytes, cancellationToken).ConfigureAwait(false);
            if (status != 200)
            {
                _token = null;
                _refreshAtUtc = DateTime.MinValue;
                string detail = FirebaseHttp.TryReadError(responseBody) ?? ("HTTP " + status);
                throw new FirebaseAppCheckException("App Check token exchange failed (" + status + "): " + detail, status);
            }
            try
            {
                using JsonDocument doc = JsonDocument.Parse(responseBody);
                JsonElement root = doc.RootElement;
                string token = root.TryGetProperty("token", out JsonElement tokenEl) && tokenEl.ValueKind == JsonValueKind.String
                    ? tokenEl.GetString() ?? string.Empty : string.Empty;
                if (string.IsNullOrWhiteSpace(token))
                    throw new FirebaseAppCheckException("The App Check token exchange returned an empty token.");
                int ttl = root.TryGetProperty("ttl", out JsonElement ttlEl) && ttlEl.ValueKind == JsonValueKind.String
                    ? ParseTtlSeconds(ttlEl.GetString()) : DefaultTtlSeconds;
                _token = token;
                _refreshAtUtc = DateTime.UtcNow.AddSeconds(Math.Clamp(ttl / 2, 60, 3000));
                return token;
            }
            catch (JsonException ex)
            {
                throw new FirebaseAppCheckException("The App Check token exchange returned an invalid response.", 0, ex);
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Best-effort variant for Auth/Firestore: a temporarily unavailable debug token must not block
    /// sign-in or sync when App Check enforcement is disabled. Cancellation is still propagated.
    /// </summary>
    public async Task<string?> TryGetTokenAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        if (!IsConfigured) return null;
        try
        {
            return await GetTokenAsync(forceRefresh, cancellationToken).ConfigureAwait(false);
        }
        catch (FirebaseAppCheckException)
        {
            return null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private static int ParseTtlSeconds(string? ttl)
    {
        if (string.IsNullOrWhiteSpace(ttl)) return DefaultTtlSeconds;
        string clean = ttl.Trim();
        if (clean.EndsWith('s')) clean = clean[..^1];
        return double.TryParse(clean, System.Globalization.NumberStyles.Float,
                   System.Globalization.CultureInfo.InvariantCulture, out double seconds)
               && seconds >= 30 && seconds <= 86400
            ? (int)seconds
            : DefaultTtlSeconds;
    }
}
