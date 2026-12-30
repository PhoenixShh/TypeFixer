using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TypeFlow.Core;

public sealed record FirebaseSession(
    string Uid,
    string Email,
    string IdToken,
    string RefreshToken,
    DateTimeOffset ExpiresAtUtc,
    string? DisplayName = null,
    bool EmailVerified = false);

public enum FirebaseAuthError
{
    NotConfigured,
    Cancelled,
    Timeout,
    StateMismatch,
    SignInFailed,
    RefreshFailed,
    InvalidResponse,
    Network,
    AppCheckFailed
}

public sealed class FirebaseAuthException : Exception
{
    public FirebaseAuthError Code { get; }
    public FirebaseAuthException(FirebaseAuthError code, string message, Exception? inner = null) : base(message, inner) => Code = code;
}

public sealed record GoogleCallback(string Code, string? Error);

public sealed record GoogleIdentityClaims(string Subject, string? Email, bool EmailVerified, string? Name);

public sealed class FirebaseSessionStore
{
    private const string FileName = "firebase-session.bin";
    private const string Scope = "FirebaseSession";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static bool Save(FirebaseSession session)
    {
        try
        {
            return LocalSecretStore.Save(FileName, Scope, JsonSerializer.SerializeToUtf8Bytes(session, JsonOptions));
        }
        catch
        {
            return false;
        }
    }

    public static FirebaseSession? Load()
    {
        byte[]? bytes = LocalSecretStore.Load(FileName, Scope);
        if (bytes is null || bytes.Length == 0) return null;
        try
        {
            FirebaseSession? session = JsonSerializer.Deserialize<FirebaseSession>(bytes, JsonOptions);
            if (session is null || string.IsNullOrWhiteSpace(session.Uid) || string.IsNullOrWhiteSpace(session.RefreshToken))
                return null;
            return session;
        }
        catch
        {
            return null;
        }
    }

    public static void Delete() => LocalSecretStore.Delete(FileName);
}

public static class GoogleOAuth
{
    public const string AuthorizationEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    public const string TokenEndpoint = "https://oauth2.googleapis.com/token";

    public static (string Verifier, string Challenge) CreatePkce()
    {
        byte[] verifierBytes = RandomNumberGenerator.GetBytes(48);
        string verifier = Base64Url(verifierBytes);
        string challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        return (verifier, challenge);
    }

    public static string RandomUrlSafe(int byteCount = 32) => Base64Url(RandomNumberGenerator.GetBytes(byteCount));

    public static string BuildAuthorizationUrl(
        FirebaseClientConfig config,
        string redirectUri,
        string state,
        string codeChallenge,
        string nonce)
    {
        if (!config.IsGoogleSignInConfigured)
            throw new FirebaseAuthException(FirebaseAuthError.NotConfigured, "Google sign-in is not configured in this build.");
        var query = new List<string>
        {
            "client_id=" + Uri.EscapeDataString(config.GoogleClientId),
            "redirect_uri=" + Uri.EscapeDataString(redirectUri),
            "response_type=code",
            "scope=" + Uri.EscapeDataString("openid email profile"),
            "state=" + Uri.EscapeDataString(state),
            "code_challenge=" + Uri.EscapeDataString(codeChallenge),
            "code_challenge_method=S256",
            "nonce=" + Uri.EscapeDataString(nonce),
            "prompt=select_account"
        };
        return AuthorizationEndpoint + "?" + string.Join("&", query);
    }

    public static GoogleCallback ParseCallback(string requestTarget, string expectedState)
    {
        if (string.IsNullOrWhiteSpace(requestTarget))
            throw new FirebaseAuthException(FirebaseAuthError.InvalidResponse, "Empty OAuth callback.");
        string target = requestTarget.Trim();
        if (!Uri.TryCreate(target, UriKind.Absolute, out Uri? uri))
        {
            if (!target.StartsWith('/')) target = "/" + target;
            if (!Uri.TryCreate("http://127.0.0.1" + target, UriKind.Absolute, out uri))
                throw new FirebaseAuthException(FirebaseAuthError.InvalidResponse, "Malformed OAuth callback.");
        }
        Dictionary<string, string> query = ParseQuery(uri.Query);
        // The state must be present and valid even on an error callback; otherwise a stray or
        // injected request could terminate the pending sign-in without proving it belongs to us.
        if (!query.TryGetValue("state", out string? state) || !FixedTimeEquals(state, expectedState))
            throw new FirebaseAuthException(FirebaseAuthError.StateMismatch, "OAuth state mismatch.");
        if (query.TryGetValue("error", out string? error) && !string.IsNullOrWhiteSpace(error))
            return new GoogleCallback(string.Empty, error);
        if (!query.TryGetValue("code", out string? code) || string.IsNullOrWhiteSpace(code))
            throw new FirebaseAuthException(FirebaseAuthError.InvalidResponse, "OAuth callback has no code.");
        return new GoogleCallback(code, null);
    }

    /// <summary>
    /// Validates claims of a Google ID token received directly over TLS from Google's token
    /// endpoint. The JWS signature is not re-verified locally; instead the token's origin is
    /// pinned to https://oauth2.googleapis.com/token and bound with state + PKCE + nonce.
    /// Do not reuse this method for tokens from any other source.
    /// </summary>
    public static GoogleIdentityClaims ValidateIdToken(string idToken, string expectedClientId, string expectedNonce)
    {
        if (string.IsNullOrWhiteSpace(idToken) || string.IsNullOrWhiteSpace(expectedClientId))
            throw new FirebaseAuthException(FirebaseAuthError.InvalidResponse, "Google ID token is missing.");
        string[] parts = idToken.Split('.');
        if (parts.Length != 3)
            throw new FirebaseAuthException(FirebaseAuthError.InvalidResponse, "Google ID token is malformed.");
        byte[] payload;
        try { payload = FromBase64Url(parts[1]); }
        catch { throw new FirebaseAuthException(FirebaseAuthError.InvalidResponse, "Google ID token payload is invalid."); }
        try
        {
            using JsonDocument doc = JsonDocument.Parse(payload);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new FirebaseAuthException(FirebaseAuthError.InvalidResponse, "Google ID token payload is invalid.");
            string? issuer = root.TryGetProperty("iss", out JsonElement iss) && iss.ValueKind == JsonValueKind.String ? iss.GetString() : null;
            if (issuer is not ("https://accounts.google.com" or "accounts.google.com"))
                throw new FirebaseAuthException(FirebaseAuthError.InvalidResponse, "Google ID token issuer is invalid.");
            bool audienceMatch = false;
            if (root.TryGetProperty("aud", out JsonElement aud))
            {
                if (aud.ValueKind == JsonValueKind.String) audienceMatch = aud.GetString() == expectedClientId;
                else if (aud.ValueKind == JsonValueKind.Array)
                    audienceMatch = aud.EnumerateArray().Any(item => item.ValueKind == JsonValueKind.String && item.GetString() == expectedClientId);
            }
            if (!audienceMatch)
                throw new FirebaseAuthException(FirebaseAuthError.InvalidResponse, "Google ID token audience is invalid.");
            string? nonce = root.TryGetProperty("nonce", out JsonElement n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            if (string.IsNullOrEmpty(expectedNonce) || string.IsNullOrEmpty(nonce) || !FixedTimeEquals(nonce, expectedNonce))
                throw new FirebaseAuthException(FirebaseAuthError.InvalidResponse, "Google ID token nonce is invalid.");
            long exp = root.TryGetProperty("exp", out JsonElement expElement) && expElement.TryGetInt64(out long e) ? e : 0;
            if (exp <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                throw new FirebaseAuthException(FirebaseAuthError.InvalidResponse, "Google ID token has expired.");
            string? subject = root.TryGetProperty("sub", out JsonElement sub) && sub.ValueKind == JsonValueKind.String ? sub.GetString() : null;
            if (string.IsNullOrWhiteSpace(subject))
                throw new FirebaseAuthException(FirebaseAuthError.InvalidResponse, "Google ID token has no subject.");
            string? email = root.TryGetProperty("email", out JsonElement emailEl) && emailEl.ValueKind == JsonValueKind.String ? emailEl.GetString() : null;
            bool verified = false;
            if (root.TryGetProperty("email_verified", out JsonElement verifiedEl))
            {
                if (verifiedEl.ValueKind == JsonValueKind.True) verified = true;
                else if (verifiedEl.ValueKind == JsonValueKind.String) verified = string.Equals(verifiedEl.GetString(), "true", StringComparison.OrdinalIgnoreCase);
            }
            string? name = root.TryGetProperty("name", out JsonElement nameEl) && nameEl.ValueKind == JsonValueKind.String ? nameEl.GetString() : null;
            return new GoogleIdentityClaims(subject, email, verified, name);
        }
        catch (FirebaseAuthException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new FirebaseAuthException(FirebaseAuthError.InvalidResponse, "Google ID token payload is invalid.", ex);
        }
    }

    public static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] FromBase64Url(string value)
    {
        string padded = value.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2: padded += "=="; break;
            case 3: padded += "="; break;
            case 1: throw new FormatException("Invalid base64url length.");
        }
        return Convert.FromBase64String(padded);
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        string text = query.StartsWith('?') ? query[1..] : query;
        foreach (string part in text.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            string key = eq >= 0 ? part[..eq] : part;
            string value = eq >= 0 ? part[(eq + 1)..] : string.Empty;
            try
            {
                key = Uri.UnescapeDataString(key.Replace('+', ' '));
                value = Uri.UnescapeDataString(value.Replace('+', ' '));
            }
            catch
            {
                continue;
            }
            if (key.Length > 0 && !result.ContainsKey(key)) result[key] = value;
        }
        return result;
    }

    private static bool FixedTimeEquals(string left, string right)
    {
        byte[] a = Encoding.UTF8.GetBytes(left);
        byte[] b = Encoding.UTF8.GetBytes(right);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }
}

/// <summary>Minimal loopback HTTP listener for OAuth redirects (no admin URL ACL required).</summary>
public sealed class LoopbackOAuthListener : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _lifetime = new();
    private bool _disposed;

    public LoopbackOAuthListener()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start(4);
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
    }

    public int Port { get; }
    public string RedirectUri => $"http://127.0.0.1:{Port}/";

    public async Task<GoogleCallback> WaitForCallbackAsync(string expectedState, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        timeoutCts.CancelAfter(timeout);
        while (true)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                if (cancellationToken.IsCancellationRequested)
                    throw new FirebaseAuthException(FirebaseAuthError.Cancelled, "Google sign-in was cancelled.");
                throw new FirebaseAuthException(FirebaseAuthError.Timeout, "Google sign-in timed out.");
            }
            catch (Exception ex) when ((ex is SocketException || ex is ObjectDisposedException) && _lifetime.IsCancellationRequested)
            {
                // The listener was disposed while accepting; report a cancellation instead of a raw socket error.
                throw new FirebaseAuthException(FirebaseAuthError.Cancelled, "Google sign-in was cancelled.");
            }
            using (client)
            {
                // A stray connection (e.g. a browser favicon prefetch) must not be able to hold the
                // loop or consume the overall sign-in timeout; each connection gets its own deadline.
                using var connectionCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token);
                connectionCts.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    NetworkStream stream = client.GetStream();
                    string requestText = await ReadRequestAsync(stream, connectionCts.Token).ConfigureAwait(false);
                    string target = ExtractRequestTarget(requestText);
                    GoogleCallback? callback = null;
                    string? failure = null;
                    try
                    {
                        callback = GoogleOAuth.ParseCallback(target, expectedState);
                    }
                    catch (FirebaseAuthException ex) when (ex.Code == FirebaseAuthError.StateMismatch)
                    {
                        failure = "State mismatch";
                    }
                    catch (FirebaseAuthException ex)
                    {
                        failure = ex.Message;
                    }
                    if (callback is not null)
                    {
                        await WriteResponseAsync(stream, 200, "ورود انجام شد. می‌توانید این پنجره را ببندید.", connectionCts.Token).ConfigureAwait(false);
                        if (!string.IsNullOrEmpty(callback.Error))
                            throw new FirebaseAuthException(FirebaseAuthError.SignInFailed, "Google sign-in was cancelled or denied.");
                        return callback;
                    }
                    await WriteResponseAsync(stream, 400, failure ?? "درخواست نامعتبر است.", connectionCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && !timeoutCts.IsCancellationRequested)
                {
                    // Per-connection deadline expired; drop this connection and keep waiting.
                    continue;
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new FirebaseAuthException(FirebaseAuthError.Timeout, "Google sign-in timed out.");
                }
            }
        }
    }

    private static async Task<string> ReadRequestAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[8192];
        using var collected = new MemoryStream();
        while (collected.Length < 16384)
        {
            int read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read <= 0) break;
            collected.Write(buffer, 0, read);
            byte[] data = collected.ToArray();
            int headerEnd = FindHeaderEnd(data);
            if (headerEnd >= 0) return Encoding.ASCII.GetString(data, 0, headerEnd + 4);
        }
        byte[] all = collected.ToArray();
        return Encoding.ASCII.GetString(all);
    }

    private static int FindHeaderEnd(byte[] data)
    {
        for (int i = 0; i + 3 < data.Length; i++)
        {
            if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n') return i;
        }
        return -1;
    }

    private static string ExtractRequestTarget(string requestText)
    {
        int end = requestText.IndexOf('\n');
        string first = end >= 0 ? requestText[..end] : requestText;
        string[] parts = first.Trim().Split(' ');
        if (parts.Length < 2) return string.Empty;
        return parts[1];
    }

    private static async Task WriteResponseAsync(NetworkStream stream, int status, string message, CancellationToken cancellationToken)
    {
        string safe = WebUtility.HtmlEncode(message);
        string body = "<!doctype html><html lang=\"fa\" dir=\"rtl\"><head><meta charset=\"utf-8\"><title>TypeFixer</title></head>" +
                      "<body style=\"font-family:Segoe UI,Tahoma,sans-serif;background:#18191f;color:#f5f1e8;display:flex;align-items:center;justify-content:center;height:100vh;margin:0\">" +
                      "<div style=\"max-width:520px;text-align:center;padding:28px;border:1px solid #2a2c36;border-radius:16px;background:#20222b\">" +
                      "<h2 style=\"margin:0 0 8px;color:#e8b25c\">TypeFixer</h2><p style=\"margin:0\">" + safe + "</p></div></body></html>";
        byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
        string header = $"HTTP/1.1 {status} {(status == 200 ? "OK" : "Bad Request")}\r\n" +
                        "Content-Type: text/html; charset=utf-8\r\n" +
                        "Cache-Control: no-store\r\n" +
                        "X-Content-Type-Options: nosniff\r\n" +
                        $"Content-Length: {bodyBytes.Length}\r\n" +
                        "Connection: close\r\n\r\n";
        byte[] head = Encoding.ASCII.GetBytes(header);
        await stream.WriteAsync(head, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(bodyBytes, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _lifetime.Cancel(); } catch { }
        try { _listener.Dispose(); } catch { }
        _lifetime.Dispose();
    }
}

/// <summary>Google-only Firebase Authentication over the official REST APIs.</summary>
public sealed class FirebaseAuthClient
{
    private const string IdentityToolkitBase = "https://identitytoolkit.googleapis.com/v1/";
    private const string SecureTokenBase = "https://securetoken.googleapis.com/v1/";
    private const int MaxResponseBytes = 256 * 1024;

    private readonly FirebaseClientConfig _config;
    private readonly HttpClient _http;
    private readonly FirebaseAppCheckProvider _appCheck;
    private readonly Func<string, Task> _openBrowser;
    private readonly TimeSpan _signInTimeout;

    /// <param name="openBrowser">Receives the validated Google authorization URL; the host app opens it in the system browser.</param>
    public FirebaseAuthClient(
        FirebaseClientConfig config,
        Func<string, Task> openBrowser,
        HttpMessageHandler? handler = null,
        TimeSpan? signInTimeout = null,
        FirebaseAppCheckProvider? appCheck = null)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _openBrowser = openBrowser ?? throw new ArgumentNullException(nameof(openBrowser));
        _http = FirebaseHttp.CreateClient(handler, TimeSpan.FromSeconds(30));
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", FirebaseHttp.UserAgent);
        _appCheck = appCheck ?? new FirebaseAppCheckProvider(config, handler);
        _signInTimeout = signInTimeout ?? TimeSpan.FromMinutes(3);
    }

    public FirebaseClientConfig Config => _config;

    public async Task<FirebaseSession> SignInWithGoogleAsync(CancellationToken cancellationToken = default)
    {
        if (!_config.IsGoogleSignInConfigured)
            throw new FirebaseAuthException(FirebaseAuthError.NotConfigured, "Google sign-in is not configured in this build.");
        using var listener = new LoopbackOAuthListener();
        string state = GoogleOAuth.RandomUrlSafe(24);
        string nonce = GoogleOAuth.RandomUrlSafe(24);
        (string verifier, string challenge) = GoogleOAuth.CreatePkce();
        string url = GoogleOAuth.BuildAuthorizationUrl(_config, listener.RedirectUri, state, challenge, nonce);
        try
        {
            await _openBrowser(url).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            throw new FirebaseAuthException(FirebaseAuthError.SignInFailed, "Could not open the system browser.", ex);
        }
        GoogleCallback callback = await listener.WaitForCallbackAsync(state, _signInTimeout, cancellationToken).ConfigureAwait(false);

        // Exchange the authorization code for Google tokens.
        using var tokenRequest = new HttpRequestMessage(HttpMethod.Post, GoogleOAuth.TokenEndpoint);
        var form = new List<KeyValuePair<string, string>>
        {
            new("code", callback.Code),
            new("client_id", _config.GoogleClientId),
            new("redirect_uri", listener.RedirectUri),
            new("grant_type", "authorization_code"),
            new("code_verifier", verifier)
        };
        if (!string.IsNullOrWhiteSpace(_config.GoogleClientSecret))
            form.Add(new KeyValuePair<string, string>("client_secret", _config.GoogleClientSecret));
        tokenRequest.Content = new FormUrlEncodedContent(form);
        tokenRequest.Headers.TryAddWithoutValidation("Accept", "application/json");
        (int tokenStatus, byte[] tokenBody) = await SendAsync(tokenRequest, cancellationToken).ConfigureAwait(false);
        if (tokenStatus != 200)
            throw new FirebaseAuthException(FirebaseAuthError.SignInFailed, "Google token exchange failed: " + (FirebaseHttp.TryReadError(tokenBody) ?? ("HTTP " + tokenStatus)));
        string googleIdToken;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(tokenBody);
            googleIdToken = doc.RootElement.TryGetProperty("id_token", out JsonElement id) && id.ValueKind == JsonValueKind.String
                ? id.GetString() ?? string.Empty : string.Empty;
        }
        catch (Exception ex)
        {
            throw new FirebaseAuthException(FirebaseAuthError.InvalidResponse, "Google token response is invalid.", ex);
        }
        GoogleIdentityClaims claims = GoogleOAuth.ValidateIdToken(googleIdToken, _config.GoogleClientId, nonce);

        // Sign in to Firebase with the verified Google ID token. App Check is best-effort here so
        // an exchange hiccup does not break sign-in while enforcement is disabled.
        string signInUrl = IdentityToolkitBase + "accounts:signInWithIdp?key=" + Uri.EscapeDataString(_config.ApiKey);
        string? appCheckToken = await _appCheck.TryGetTokenAsync(false, cancellationToken).ConfigureAwait(false);
        for (int attempt = 0; ; attempt++)
        {
            var body = new Dictionary<string, object>
            {
                ["postBody"] = "id_token=" + googleIdToken + "&providerId=google.com",
                ["requestUri"] = listener.RedirectUri,
                ["returnIdpCredential"] = false,
                ["returnSecureToken"] = true
            };
            using var signInRequest = new HttpRequestMessage(HttpMethod.Post, signInUrl)
            {
                Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
            };
            if (!string.IsNullOrWhiteSpace(appCheckToken))
                signInRequest.Headers.TryAddWithoutValidation("X-Firebase-AppCheck", appCheckToken);
            (int status, byte[] responseBody) = await SendAsync(signInRequest, cancellationToken).ConfigureAwait(false);
            if (status == 401 && IsAppCheckRejection(responseBody))
            {
                if (attempt == 0)
                {
                    appCheckToken = await _appCheck.TryGetTokenAsync(true, cancellationToken).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(appCheckToken)) continue;
                }
                throw new FirebaseAuthException(FirebaseAuthError.AppCheckFailed,
                    "Firebase App Check rejected the sign-in request: " + (FirebaseHttp.TryReadError(responseBody) ?? "401"));
            }
            if (status != 200)
                throw new FirebaseAuthException(FirebaseAuthError.SignInFailed, "Firebase sign-in failed: " + (FirebaseHttp.TryReadError(responseBody) ?? ("HTTP " + status)));
            return ParseSignInResponse(responseBody, claims);
        }
    }

    public async Task<FirebaseSession> EnsureFreshAsync(FirebaseSession session, bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!forceRefresh && session.ExpiresAtUtc > DateTimeOffset.UtcNow.AddMinutes(2)) return session;
        if (string.IsNullOrWhiteSpace(session.RefreshToken) || !_config.IsConfigured)
            throw new FirebaseAuthException(FirebaseAuthError.RefreshFailed, "The session cannot be refreshed; sign in again.");
        string url = SecureTokenBase + "token?key=" + Uri.EscapeDataString(_config.ApiKey);
        string? appCheckToken = await _appCheck.TryGetTokenAsync(false, cancellationToken).ConfigureAwait(false);
        int status;
        byte[] body;
        for (int attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new FormUrlEncodedContent(new[]
                {
                    new KeyValuePair<string, string>("grant_type", "refresh_token"),
                    new KeyValuePair<string, string>("refresh_token", session.RefreshToken)
                })
            };
            if (!string.IsNullOrWhiteSpace(appCheckToken))
                request.Headers.TryAddWithoutValidation("X-Firebase-AppCheck", appCheckToken);
            (status, body) = await SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (status == 401 && IsAppCheckRejection(body))
            {
                if (attempt == 0)
                {
                    appCheckToken = await _appCheck.TryGetTokenAsync(true, cancellationToken).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(appCheckToken)) continue;
                }
                throw new FirebaseAuthException(FirebaseAuthError.AppCheckFailed,
                    "Firebase App Check rejected the session refresh: " + (FirebaseHttp.TryReadError(body) ?? "401"));
            }
            break;
        }
        if (status != 200)
        {
            string refreshDetail = FirebaseHttp.TryReadError(body) ?? ("HTTP " + status);
            // Transient server, quota or throttling errors must not erase a stored session; only a
            // credential error means the refresh token is no longer usable.
            if (status >= 500 || status == 429 || status == 408)
                throw new FirebaseAuthException(FirebaseAuthError.Network, "Session refresh failed temporarily: " + refreshDetail);
            throw new FirebaseAuthException(FirebaseAuthError.RefreshFailed, "Session refresh failed: " + refreshDetail);
        }
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            string idToken = ReadString(root, "id_token");
            string refreshToken = ReadString(root, "refresh_token");
            string uid = ReadString(root, "user_id");
            int expiresIn = int.TryParse(ReadString(root, "expires_in"), out int parsed) ? parsed : 3600;
            if (string.IsNullOrWhiteSpace(idToken) || string.IsNullOrWhiteSpace(refreshToken) || string.IsNullOrWhiteSpace(uid))
                throw new FirebaseAuthException(FirebaseAuthError.InvalidResponse, "Token refresh response is incomplete.");
            if (uid != session.Uid)
                throw new FirebaseAuthException(FirebaseAuthError.RefreshFailed, "Token refresh returned a different user.");
            return session with
            {
                IdToken = idToken,
                RefreshToken = refreshToken,
                ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(Math.Clamp(expiresIn, 60, 86400))
            };
        }
        catch (FirebaseAuthException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new FirebaseAuthException(FirebaseAuthError.InvalidResponse, "Token refresh response is invalid.", ex);
        }
    }

    private FirebaseSession ParseSignInResponse(byte[] body, GoogleIdentityClaims claims)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            string idToken = ReadString(root, "idToken");
            string refreshToken = ReadString(root, "refreshToken");
            string uid = ReadString(root, "localId");
            string email = ReadString(root, "email");
            if (string.IsNullOrWhiteSpace(email)) email = claims.Email ?? string.Empty;
            string? displayName = ReadString(root, "displayName");
            if (string.IsNullOrWhiteSpace(displayName)) displayName = claims.Name;
            int expiresIn = int.TryParse(ReadString(root, "expiresIn"), out int parsed) ? parsed : 3600;
            if (string.IsNullOrWhiteSpace(idToken) || string.IsNullOrWhiteSpace(refreshToken) || string.IsNullOrWhiteSpace(uid))
                throw new FirebaseAuthException(FirebaseAuthError.InvalidResponse, "Firebase sign-in response is incomplete.");
            bool verified = claims.EmailVerified;
            if (root.TryGetProperty("emailVerified", out JsonElement verifiedEl) && verifiedEl.ValueKind == JsonValueKind.True)
                verified = true;
            return new FirebaseSession(uid, email, idToken, refreshToken,
                DateTimeOffset.UtcNow.AddSeconds(Math.Clamp(expiresIn, 60, 86400)), displayName, verified);
        }
        catch (FirebaseAuthException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new FirebaseAuthException(FirebaseAuthError.InvalidResponse, "Firebase sign-in response is invalid.", ex);
        }
    }

    private static string ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty : string.Empty;

    private static bool IsAppCheckRejection(byte[] body)
    {
        string reason = (FirebaseHttp.TryReadError(body) ?? string.Empty).ToLowerInvariant();
        return reason.Contains("app check") || reason.Contains("app_check") || reason.Contains("appcheck");
    }

    private async Task<(int Status, byte[] Body)> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await FirebaseHttp.SendAsync(_http, request, MaxResponseBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new FirebaseAuthException(FirebaseAuthError.Cancelled, "Sign-in was cancelled.");
        }
        catch (TaskCanceledException ex)
        {
            throw new FirebaseAuthException(FirebaseAuthError.Network, "The authentication request timed out.", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new FirebaseAuthException(FirebaseAuthError.Network, "Could not reach Google authentication.", ex);
        }
        catch (InvalidDataException ex)
        {
            throw new FirebaseAuthException(FirebaseAuthError.InvalidResponse, "The authentication response was too large.", ex);
        }
    }
}
