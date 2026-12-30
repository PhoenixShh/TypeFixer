using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TypeFlow.Core;
using Xunit;

namespace TypeFlow.Tests;

public sealed class ReleaseHardeningTests
{
    private static FirebaseClientConfig AppCheckConfig() => FirebaseConfig.Create(
        "demo-project",
        "AIzaFAKEKEY1234567890",
        "123456789012-abcdefghijklmnopqrstuvwxyz.apps.googleusercontent.com",
        "GOCSPX-fake-secret-123",
        "us-central1",
        functionsDeployed: true,
        appCheckAppId: "1:123456789012:web:abcdef0123456789",
        appCheckDebugToken: "00000000-0000-4000-8000-000000000000");

    private sealed class Handler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, string?, HttpResponseMessage> Responder { get; set; } =
            (_, _) => new HttpResponseMessage(HttpStatusCode.NotFound);
        public List<(string Url, string? Body, string? AppCheck)> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            string? appCheck = request.Headers.TryGetValues("X-Firebase-AppCheck", out IEnumerable<string>? values)
                ? string.Join(",", values) : null;
            Requests.Add((request.RequestUri!.ToString(), body, appCheck));
            return Responder(request, body);
        }
    }

    private static HttpResponseMessage Json(string json, int status = 200) =>
        new((HttpStatusCode)status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string IdToken(string nonce, string clientId)
    {
        string header = Base64Url(Encoding.UTF8.GetBytes("{\"alg\":\"RS256\",\"typ\":\"JWT\"}"));
        string payload = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object?>
        {
            ["iss"] = "https://accounts.google.com",
            ["aud"] = clientId,
            ["nonce"] = nonce,
            ["sub"] = "sub-1",
            ["email"] = "user@example.com",
            ["email_verified"] = true,
            ["exp"] = DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds()
        }));
        return header + "." + payload + ".sig";
    }

    [Fact]
    public void StartupArgsBuildAndParseQuotedRunValues()
    {
        string value = StartupArgs.BuildRunValue(@"C:\Program Files\TypeFixer\TypeFixer.exe", background: true);
        Assert.Equal("\"C:\\Program Files\\TypeFixer\\TypeFixer.exe\" --startup", value);
        Assert.Equal(@"C:\Program Files\TypeFixer\TypeFixer.exe", StartupArgs.ExecutableFromRunValue(value));
        Assert.Equal(@"C:\TypeFixer\TypeFixer.exe", StartupArgs.ExecutableFromRunValue("\"C:\\TypeFixer\\TypeFixer.exe\""));
        Assert.Equal(@"C:\TypeFixer\TypeFixer.exe", StartupArgs.ExecutableFromRunValue(@"C:\TypeFixer\TypeFixer.exe --startup"));
        Assert.True(StartupArgs.IsStartupLaunch(new[] { "--data", "x", "--STARTUP" }));
        Assert.False(StartupArgs.IsStartupLaunch(new[] { "--portable" }));
        Assert.False(new AppSettings().ShowDesktopNotifications);
    }

    [Fact]
    public async Task AppCheckProviderExchangesOnceAndCachesToken()
    {
        var handler = new Handler();
        int exchanges = 0;
        handler.Responder = (request, _) =>
        {
            Assert.Contains("content-firebaseappcheck.googleapis.com/v1/projects/123456789012/apps/1:123456789012:web:abcdef0123456789:exchangeDebugToken", request.RequestUri!.ToString());
            exchanges++;
            return Json("{\"token\":\"appcheck-1\",\"ttl\":\"3600s\"}");
        };
        var provider = new FirebaseAppCheckProvider(AppCheckConfig(), handler);
        Assert.True(provider.IsConfigured);
        Assert.Equal("appcheck-1", await provider.GetTokenAsync(false, CancellationToken.None));
        Assert.Equal("appcheck-1", await provider.GetTokenAsync(false, CancellationToken.None));
        Assert.Equal(1, exchanges);
        Assert.Contains("\"debug_token\":\"00000000-0000-4000-8000-000000000000\"", handler.Requests[0].Body);
    }

    [Fact]
    public async Task FirestoreRequestsSendAppCheckHeader()
    {
        var handler = new Handler();
        handler.Responder = (request, _) =>
        {
            string url = request.RequestUri!.ToString();
            if (url.Contains("content-firebaseappcheck.googleapis.com")) return Json("{\"token\":\"appcheck-1\",\"ttl\":\"3600s\"}");
            Assert.Equal("appcheck-1", request.Headers.TryGetValues("X-Firebase-AppCheck", out IEnumerable<string>? v) ? string.Join(",", v) : null);
            return Json("{\"name\":\"projects/demo-project/databases/(default)/documents/users/u/sync/state\",\"fields\":{}}");
        };
        var client = new FirestoreRestClient(AppCheckConfig(), handler);
        FirestoreDocument? doc = await client.GetDocumentAsync("users/u/sync/state", "id-token");
        Assert.NotNull(doc);
        Assert.Contains(handler.Requests, r => r.Url.EndsWith("/users/u/sync/state") && r.AppCheck == "appcheck-1");
    }

    [Fact]
    public async Task GoogleSignInUsesRedirectUriAndSendsAppCheckWithRetry()
    {
        var handler = new Handler();
        string nonce = "";
        string challenge = "";
        int signInCalls = 0;
        int appCheckExchanges = 0;
        handler.Responder = (request, body) =>
        {
            string url = request.RequestUri!.ToString();
            if (url.Contains("content-firebaseappcheck.googleapis.com"))
            {
                appCheckExchanges++;
                return Json("{\"token\":\"appcheck-" + appCheckExchanges + "\",\"ttl\":\"3600s\"}");
            }
            if (url.StartsWith("https://oauth2.googleapis.com/token"))
                return Json("{\"id_token\":\"" + IdToken(nonce, AppCheckConfig().GoogleClientId) + "\"}");
            if (url.StartsWith("https://identitytoolkit.googleapis.com/v1/accounts:signInWithIdp"))
            {
                signInCalls++;
                Assert.NotNull(body);
                using JsonDocument doc = JsonDocument.Parse(body!);
                string requestUri = doc.RootElement.GetProperty("requestUri").GetString()!;
                Assert.StartsWith("http://127.0.0.1:", requestUri);
                Assert.EndsWith("/", requestUri);
                if (signInCalls == 1)
                    return Json("{\"error\":{\"code\":401,\"message\":\"Firebase App Check token is invalid.\"}}", 401);
                return Json("{\"idToken\":\"firebase-id\",\"refreshToken\":\"refresh\",\"localId\":\"uid-1\",\"email\":\"user@example.com\",\"expiresIn\":\"3600\"}");
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        };

        var auth = new FirebaseAuthClient(AppCheckConfig(), url =>
        {
            var query = new Uri(url).Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2))
                .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p.Length > 1 ? p[1] : ""));
            nonce = query["nonce"];
            challenge = query["code_challenge"];
            string state = query["state"];
            string redirect = query["redirect_uri"];
            _ = Task.Run(async () =>
            {
                using var http = new HttpClient();
                await http.GetAsync(redirect + "?code=test-code&state=" + Uri.EscapeDataString(state));
            });
            return Task.CompletedTask;
        }, handler);

        FirebaseSession session = await auth.SignInWithGoogleAsync();
        Assert.Equal("uid-1", session.Uid);
        Assert.Equal(2, signInCalls);
        Assert.Equal(2, appCheckExchanges);
        Assert.NotEmpty(challenge);
        Assert.Contains(handler.Requests, r => r.Url.StartsWith("https://identitytoolkit.googleapis.com/") && r.AppCheck == "appcheck-1");
        Assert.Contains(handler.Requests, r => r.Url.StartsWith("https://identitytoolkit.googleapis.com/") && r.AppCheck == "appcheck-2");
    }
}
