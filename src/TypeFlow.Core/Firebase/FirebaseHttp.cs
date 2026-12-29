using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TypeFlow.Core;

/// <summary>Shared HTTP helpers for Google/Firebase REST calls with strict transport defaults.</summary>
internal static class FirebaseHttp
{
    public const int MaxErrorBytes = 16 * 1024;

    public static HttpClient CreateClient(HttpMessageHandler? handler, TimeSpan timeout)
    {
        if (handler is null)
        {
            // A finite connect timeout prevents a dead host/proxy from stalling the full request
            // timeout. Loopback (Ollama, local custom providers) bypasses the system proxy.
            return new HttpClient(new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.None,
                UseCookies = false,
                ConnectTimeout = TimeSpan.FromSeconds(10),
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
                UseProxy = true,
                Proxy = new LoopbackBypassProxy(HttpClient.DefaultProxy)
            }, disposeHandler: true)
            {
                Timeout = timeout
            };
        }
        return new HttpClient(handler, disposeHandler: false) { Timeout = timeout };
    }

    private sealed class LoopbackBypassProxy : IWebProxy
    {
        private readonly IWebProxy _inner;

        public LoopbackBypassProxy(IWebProxy inner) => _inner = inner;

        public ICredentials? Credentials
        {
            get => _inner.Credentials;
            set => _inner.Credentials = value;
        }

        public Uri? GetProxy(Uri destination) =>
            IsLoopbackHost(destination.Host) ? destination : _inner.GetProxy(destination);

        public bool IsBypassed(Uri host) =>
            IsLoopbackHost(host.Host) || _inner.IsBypassed(host);
    }

    public static string UserAgent
    {
        get
        {
            Version? version = typeof(FirebaseHttp).Assembly.GetName().Version;
            return "TypeFixer/" + (version is null ? "0.0.0" : version.ToString(3));
        }
    }

    public static async Task<(int Status, byte[] Body)> SendAsync(
        HttpClient http,
        HttpRequestMessage request,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await http
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        byte[] body = await ReadCappedAsync(stream, maxBytes, cancellationToken).ConfigureAwait(false);
        return ((int)response.StatusCode, body);
    }

    public static async Task<byte[]> ReadCappedAsync(Stream stream, int maxBytes, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        byte[] buffer = new byte[16384];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (output.Length + read > maxBytes)
                throw new InvalidDataException("Server response exceeds the size limit.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    public static string DecodeUtf8(byte[] body) => body.Length == 0 ? string.Empty : Encoding.UTF8.GetString(body);

    public static string? TryReadError(byte[] body)
    {
        if (body.Length == 0) return null;
        string text = DecodeUtf8(body);
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                string? oauthDescription = root.TryGetProperty("error_description", out JsonElement descriptionEl) &&
                                            descriptionEl.ValueKind == JsonValueKind.String ? descriptionEl.GetString() : null;
                if (root.TryGetProperty("error", out JsonElement error))
                {
                    if (error.ValueKind == JsonValueKind.String)
                    {
                        string? errorCodeText = error.GetString();
                        if (!string.IsNullOrWhiteSpace(errorCodeText))
                        {
                            // OAuth errors carry the code in "error" and the human detail in
                            // "error_description" (invalid_grant + "Token has been expired or revoked.").
                            if (!string.IsNullOrWhiteSpace(oauthDescription))
                                return Truncate(errorCodeText.Trim() + ": " + oauthDescription.Trim());
                            return Truncate(errorCodeText);
                        }
                    }
                    if (error.ValueKind == JsonValueKind.Object)
                    {
                        string? message = error.TryGetProperty("message", out JsonElement m) && m.ValueKind == JsonValueKind.String
                            ? m.GetString() : null;
                        string? status = error.TryGetProperty("status", out JsonElement s) && s.ValueKind == JsonValueKind.String
                            ? s.GetString() : null;
                        if (!string.IsNullOrWhiteSpace(message)) return Truncate(message);
                        if (!string.IsNullOrWhiteSpace(status)) return Truncate(status);
                        string? code = error.TryGetProperty("code", out JsonElement codeEl) ? ReadScalar(codeEl) : null;
                        if (!string.IsNullOrWhiteSpace(code)) return Truncate(code);
                    }
                }
                if (!string.IsNullOrWhiteSpace(oauthDescription)) return Truncate(oauthDescription);
                if (root.TryGetProperty("error", out JsonElement errorCode) && errorCode.ValueKind == JsonValueKind.Object &&
                    errorCode.TryGetProperty("status", out JsonElement statusOnly) && statusOnly.ValueKind == JsonValueKind.String)
                    return Truncate(statusOnly.GetString());
                // Mistral and other OpenAI-compatible providers put the message at the top level
                // ({"object":"error","message":"...","type":"invalid_request_error"}); FastAPI
                // validation errors use {"detail":"..."} or {"detail":[{"loc":[...],"msg":"..."}]}.
                if (root.TryGetProperty("message", out JsonElement topMessage) && topMessage.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(topMessage.GetString()))
                    return Truncate(topMessage.GetString());
                if (root.TryGetProperty("detail", out JsonElement detail))
                {
                    string? detailText = ReadDetail(detail);
                    if (!string.IsNullOrWhiteSpace(detailText)) return Truncate(detailText);
                }
                if (root.TryGetProperty("type", out JsonElement typeEl) && typeEl.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(typeEl.GetString()))
                    return Truncate(typeEl.GetString());
                if (root.TryGetProperty("code", out JsonElement topCode))
                {
                    string? codeText = ReadScalar(topCode);
                    if (!string.IsNullOrWhiteSpace(codeText)) return Truncate(codeText);
                }
            }
            if (root.ValueKind == JsonValueKind.String) return Truncate(root.GetString());
            if (root.ValueKind == JsonValueKind.Array)
            {
                string? detailText = ReadDetail(root);
                if (!string.IsNullOrWhiteSpace(detailText)) return Truncate(detailText);
            }
        }
        catch
        {
            // Not JSON: fall through to a short plain-text excerpt below.
        }
        string plain = Regex.Replace(text, "<[^>]+>", " ");
        plain = Regex.Replace(plain, @"\s+", " ").Trim();
        return plain.Length == 0 ? null : Truncate(plain);
    }

    private static string? ReadScalar(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String) return value.GetString();
        if (value.ValueKind == JsonValueKind.Number) return value.GetRawText();
        return null;
    }

    private static string? ReadDetail(JsonElement detail)
    {
        if (detail.ValueKind == JsonValueKind.String) return detail.GetString();
        if (detail.ValueKind == JsonValueKind.Object)
        {
            if (detail.TryGetProperty("message", out JsonElement message) && message.ValueKind == JsonValueKind.String)
                return message.GetString();
            if (detail.TryGetProperty("msg", out JsonElement msg) && msg.ValueKind == JsonValueKind.String)
                return msg.GetString();
            return null;
        }
        if (detail.ValueKind != JsonValueKind.Array) return null;
        var parts = new List<string>();
        foreach (JsonElement item in detail.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                parts.Add(item.GetString() ?? string.Empty);
                continue;
            }
            if (item.ValueKind != JsonValueKind.Object) continue;
            string? text = item.TryGetProperty("msg", out JsonElement msg) && msg.ValueKind == JsonValueKind.String ? msg.GetString()
                : item.TryGetProperty("message", out JsonElement message) && message.ValueKind == JsonValueKind.String ? message.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(text)) continue;
            string prefix = string.Empty;
            if (item.TryGetProperty("loc", out JsonElement loc) && loc.ValueKind == JsonValueKind.Array)
            {
                var segments = new List<string>();
                foreach (JsonElement segment in loc.EnumerateArray())
                {
                    string? part = ReadScalar(segment);
                    if (!string.IsNullOrWhiteSpace(part)) segments.Add(part);
                }
                if (segments.Count > 0) prefix = string.Join(".", segments) + ": ";
            }
            parts.Add(prefix + text);
        }
        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

    private static string? Truncate(string? value) =>
        value is null ? null : value.Length <= 300 ? value : value[..300];

    public static bool IsLoopbackHost(string host)
    {
        string clean = host.Trim().Trim('[', ']');
        if (clean.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (!IPAddress.TryParse(clean, out IPAddress? ip)) return false;
        if (IPAddress.IsLoopback(ip)) return true;
        return ip.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(ip.MapToIPv4());
    }
}
