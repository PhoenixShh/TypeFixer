using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeFlow.Core;
using Xunit;

namespace TypeFlow.Tests;

public sealed class FirebaseTests
{
    private static FirebaseClientConfig Config() => FirebaseConfig.Create(
        "demo-project",
        "AIzaFAKEKEY1234567890",
        "123456789012-abcdefghijklmnopqrstuvwxyz.apps.googleusercontent.com",
        "GOCSPX-fake-secret-123",
        "us-central1",
        functionsDeployed: true);

    private sealed class FakeHandler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, string?, HttpResponseMessage> Responder { get; set; } =
            (_, _) => new HttpResponseMessage(HttpStatusCode.NotFound);
        public List<(string Method, string Url, string? Body, string? Auth, string? ApiKey, string? AppCheck)> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            string? auth = request.Headers.TryGetValues("Authorization", out IEnumerable<string>? a) ? string.Join(",", a) : null;
            string? apiKey = request.Headers.TryGetValues("x-goog-api-key", out IEnumerable<string>? k) ? string.Join(",", k) : null;
            string? appCheck = request.Headers.TryGetValues("X-Firebase-AppCheck", out IEnumerable<string>? ac) ? string.Join(",", ac) : null;
            Requests.Add((request.Method.Method, request.RequestUri!.ToString(), body, auth, apiKey, appCheck));
            return Responder(request, body);
        }
    }

    private static HttpResponseMessage JsonResponse(string json, int status = 200) =>
        new((HttpStatusCode)status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string MakeGoogleIdToken(string nonce, string clientId, string email = "user@example.com")
    {
        string header = Base64Url(Encoding.UTF8.GetBytes("{\"alg\":\"RS256\",\"typ\":\"JWT\"}"));
        string payload = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object?>
        {
            ["iss"] = "https://accounts.google.com",
            ["aud"] = clientId,
            ["nonce"] = nonce,
            ["sub"] = "google-sub-1",
            ["email"] = email,
            ["email_verified"] = true,
            ["name"] = "Test User",
            ["exp"] = DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds()
        }));
        return header + "." + payload + ".signature";
    }

    [Fact]
    public void FirebaseConfigValidatesAndDisablesWhenEmpty()
    {
        FirebaseClientConfig disabled = FirebaseConfig.Create("", "", "", "", "");
        Assert.False(disabled.IsConfigured);
        Assert.False(disabled.IsGoogleSignInConfigured);
        Assert.Equal("us-central1", disabled.FunctionsRegion);
        Assert.Equal("", disabled.FunctionsUrl);

        FirebaseClientConfig config = Config();
        Assert.True(config.IsConfigured);
        Assert.True(config.IsGoogleSignInConfigured);
        Assert.Equal("https://us-central1-demo-project.cloudfunctions.net/typefixerAi", config.FunctionsUrl);

        Assert.False(FirebaseConfig.Create("BAD PROJECT", "short", "x", "", "").IsConfigured);
        Assert.DoesNotContain("evil", FirebaseConfig.Create("demo-project", "AIzaFAKEKEY1234567890", "id", "", "us-central1", "http://evil.example/x").FunctionsUrl);
        Assert.StartsWith("http://127.0.0.1:5001/", FirebaseConfig.Create("demo-project", "AIzaFAKEKEY1234567890", "", "", "us-central1", "http://127.0.0.1:5001/demo/us-central1/typefixerAi").FunctionsUrl);
    }

    [Fact]
    public void SyncCryptoRoundTripsAndDetectsTampering()
    {
        const string uid = "uid-1";
        const string pass = "correct horse battery";
        byte[] salt = SyncCrypto.CreateSalt();
        byte[] key = SyncCrypto.DeriveKey(pass, salt, SyncCrypto.MinIterations);
        var payload = new SyncPayload
        {
            Settings = new SyncableSettings { Theme = "paper-ink", FontScale = 1.15, SecondaryLang = 1065 },
            Snippets = new List<string> { "سلام دنیا", "Hello world" },
            UpdatedAtUtc = "2026-12-25T10:00:00Z",
            DeviceId = "device-a"
        };
        SealedPayload sealedPayload = SyncCrypto.Seal(payload, key, uid, 1, salt, SyncCrypto.MinIterations);
        SyncPayload opened = SyncCrypto.Unseal(sealedPayload.Ciphertext, sealedPayload.Nonce, key, uid, 1,
            sealedPayload.ChunkCount, salt, SyncCrypto.MinIterations);
        Assert.Equal("paper-ink", opened.Settings.Theme);
        Assert.Equal(1.15, opened.Settings.FontScale);
        Assert.Equal("سلام دنیا", opened.Snippets[0]);

        byte[] wrongKey = SyncCrypto.DeriveKey("wrong passphrase", salt, SyncCrypto.MinIterations);
        Assert.Equal(SyncError.InvalidPassphrase, Assert.Throws<SyncException>(() =>
            SyncCrypto.Unseal(sealedPayload.Ciphertext, sealedPayload.Nonce, wrongKey, uid, 1, sealedPayload.ChunkCount, salt, SyncCrypto.MinIterations)).Code);
        Assert.Equal(SyncError.InvalidPassphrase, Assert.Throws<SyncException>(() =>
            SyncCrypto.Unseal(sealedPayload.Ciphertext, sealedPayload.Nonce, key, "uid-2", 1, sealedPayload.ChunkCount, salt, SyncCrypto.MinIterations)).Code);
        Assert.Equal(SyncError.InvalidPassphrase, Assert.Throws<SyncException>(() =>
            SyncCrypto.Unseal(sealedPayload.Ciphertext, sealedPayload.Nonce, key, uid, 2, sealedPayload.ChunkCount, salt, SyncCrypto.MinIterations)).Code);

        byte[] tampered = (byte[])sealedPayload.Ciphertext.Clone();
        tampered[0] ^= 0x40;
        Assert.Throws<SyncException>(() =>
            SyncCrypto.Unseal(tampered, sealedPayload.Nonce, key, uid, 1, sealedPayload.ChunkCount, salt, SyncCrypto.MinIterations));
        Assert.Throws<SyncException>(() => SyncCrypto.ValidatePassphrase("short"));
        CryptographicOperations.ZeroMemory(key);
        CryptographicOperations.ZeroMemory(wrongKey);
    }

    [Fact]
    public void SyncCryptoSplitsAndJoinsChunks()
    {
        byte[] data = new byte[100_000];
        new Random(7).NextBytes(data);
        IReadOnlyList<byte[]> chunks = SyncCrypto.Split(data, 30_000);
        Assert.Equal(4, chunks.Count);
        byte[] joined = SyncCrypto.Join(chunks);
        Assert.Equal(data, joined);
    }

    [Fact]
    public void SyncMergeHandlesThreeWaySettingsAndSnippets()
    {
        var baseSettings = new SyncableSettings { Theme = "amber-night", FontScale = 1.0, SoundName = "sound3" };
        var local = new SyncableSettings { Theme = "paper-ink", FontScale = 1.0, SoundName = "sound1" };
        var remote = new SyncableSettings { Theme = "amber-night", FontScale = 1.1, SoundName = "sound2" };
        SyncableSettings merged = SyncMerge.MergeSettings(baseSettings, local, remote);
        Assert.Equal("paper-ink", merged.Theme);   // local changed
        Assert.Equal(1.1, merged.FontScale);        // only remote changed
        Assert.Equal("sound1", merged.SoundName);   // both changed: local wins

        var basePayload = new SyncPayload { Settings = baseSettings, Snippets = new List<string> { "a", "b" } };
        var localPayload = new SyncPayload { Settings = local, Snippets = new List<string> { "a", "c" } };
        var remotePayload = new SyncPayload { Settings = remote, Snippets = new List<string> { "a", "b", "d" } };
        SyncPayload result = SyncMerge.Merge(basePayload, localPayload, remotePayload);
        Assert.Equal(new[] { "a", "c", "d" }, result.Snippets); // "b" was removed by local, union of additions kept
        Assert.True(SyncMerge.PayloadEquals(result, SyncMerge.Merge(basePayload, localPayload, remotePayload)));
        Assert.False(SyncMerge.PayloadEquals(localPayload, remotePayload));

        SyncPayload initial = SyncMerge.MergeInitial(localPayload, remotePayload);
        Assert.Equal("paper-ink", initial.Settings.Theme);
        Assert.Equal(new[] { "a", "c", "b", "d" }, initial.Snippets);

        // A fresh device with only a local snippet must keep the account's customised cloud settings.
        var freshLocal = new SyncPayload { Settings = new SyncableSettings(), Snippets = new List<string> { "fresh" } };
        var remoteCustom = new SyncPayload
        {
            Settings = new SyncableSettings { Theme = "paper-ink", FontScale = 1.2, TranslateToLang = "en" },
            Snippets = new List<string> { "cloud" }
        };
        SyncPayload freshMerged = SyncMerge.MergeInitial(freshLocal, remoteCustom);
        Assert.Equal("paper-ink", freshMerged.Settings.Theme);
        Assert.Equal(1.2, freshMerged.Settings.FontScale);
        Assert.Equal("en", freshMerged.Settings.TranslateToLang);
        Assert.Equal(new[] { "fresh", "cloud" }, freshMerged.Snippets);

        var excluded = new AppSettings { SyncEnabled = true, SyncAuto = false, AiProvider = "byok", AiByokModel = "gemini-3.8-flash", RunAtStartup = true, Windows = { ["main"] = new WindowPlacement { Width = 1000, Height = 800 } } };
        SyncableSettings syncable = SyncableSettings.From(excluded);
        string json = JsonSerializer.Serialize(syncable, SyncJson.Options);
        Assert.DoesNotContain("syncEnabled", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("aiProvider", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("runAtStartup", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"windows\"", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GoogleOAuthBuildsPkceUrlAndParsesCallbacks()
    {
        (string verifier, string challenge) = GoogleOAuth.CreatePkce();
        Assert.Equal(Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))), challenge);
        string url = GoogleOAuth.BuildAuthorizationUrl(Config(), "http://127.0.0.1:12345/", "state-1", challenge, "nonce-1");
        Assert.StartsWith("https://accounts.google.com/o/oauth2/v2/auth?", url);
        Assert.Contains("code_challenge_method=S256", url);
        Assert.Contains("client_id=123456789012-abcdefghijklmnopqrstuvwxyz.apps.googleusercontent.com", url);
        Assert.Contains("redirect_uri=http%3A%2F%2F127.0.0.1%3A12345%2F", url);

        GoogleCallback callback = GoogleOAuth.ParseCallback("/?code=abc123&state=state-1", "state-1");
        Assert.Equal("abc123", callback.Code);
        Assert.Null(callback.Error);
        Assert.Equal(FirebaseAuthError.StateMismatch, Assert.Throws<FirebaseAuthException>(() =>
            GoogleOAuth.ParseCallback("/?code=abc&state=wrong", "state-1")).Code);
        GoogleCallback denied = GoogleOAuth.ParseCallback("/?error=access_denied&state=state-1", "state-1");
        Assert.Equal("access_denied", denied.Error);
        Assert.Equal(FirebaseAuthError.StateMismatch, Assert.Throws<FirebaseAuthException>(() =>
            GoogleOAuth.ParseCallback("/?error=access_denied", "state-1")).Code);
        Assert.Equal(FirebaseAuthError.StateMismatch, Assert.Throws<FirebaseAuthException>(() =>
            GoogleOAuth.ParseCallback("/?error=access_denied&state=wrong", "state-1")).Code);
        Assert.Throws<FirebaseAuthException>(() => GoogleOAuth.ParseCallback("/?code=abc", "state-1"));

        string token = MakeGoogleIdToken("nonce-1", Config().GoogleClientId);
        GoogleIdentityClaims claims = GoogleOAuth.ValidateIdToken(token, Config().GoogleClientId, "nonce-1");
        Assert.Equal("user@example.com", claims.Email);
        Assert.True(claims.EmailVerified);
        Assert.Throws<FirebaseAuthException>(() => GoogleOAuth.ValidateIdToken(token, Config().GoogleClientId, "other-nonce"));
        Assert.Throws<FirebaseAuthException>(() => GoogleOAuth.ValidateIdToken(MakeGoogleIdToken("nonce-1", "other-client"), Config().GoogleClientId, "nonce-1"));
        Assert.Throws<FirebaseAuthException>(() => GoogleOAuth.ValidateIdToken("not-a-jwt", Config().GoogleClientId, "nonce-1"));
    }

    [Fact]
    public async Task LoopbackListenerRejectsWrongStateAndReturnsValidCallback()
    {
        using var listener = new LoopbackOAuthListener();
        Task<GoogleCallback> waiting = listener.WaitForCallbackAsync("expected-state", TimeSpan.FromSeconds(10), CancellationToken.None);
        using var client = new HttpClient();
        using HttpResponseMessage bad = await client.GetAsync(listener.RedirectUri + "?code=evil&state=wrong");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        using HttpResponseMessage good = await client.GetAsync(listener.RedirectUri + "?code=good-code&state=expected-state");
        Assert.Equal(HttpStatusCode.OK, good.StatusCode);
        GoogleCallback callback = await waiting;
        Assert.Equal("good-code", callback.Code);
    }

    [Fact]
    public async Task GoogleSignInExchangesCodeAndRefreshesSession()
    {
        var handler = new FakeHandler();
        string capturedVerifierChallenge = "";
        string pendingNonce = string.Empty;

        handler.Responder = (request, body) =>
        {
            string url = request.RequestUri!.ToString();
            if (url.StartsWith("https://oauth2.googleapis.com/token"))
            {
                Assert.Contains("code=test-code", body);
                var form = body!.Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p.Length > 1 ? p[1] : ""));
                string challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"])));
                Assert.Equal(capturedVerifierChallenge, challenge);
                string idToken = MakeGoogleIdToken(pendingNonce, Config().GoogleClientId);
                return JsonResponse($"{{\"id_token\":\"{idToken}\",\"access_token\":\"x\"}}");
            }
            if (url.StartsWith("https://identitytoolkit.googleapis.com/v1/accounts:signInWithIdp"))
            {
                Assert.Contains("key=AIzaFAKEKEY1234567890", url);
                Assert.Contains("providerId=google.com", body);
                return JsonResponse("{\"idToken\":\"firebase-id\",\"refreshToken\":\"firebase-refresh\",\"localId\":\"uid-1\",\"email\":\"user@example.com\",\"displayName\":\"Test User\",\"expiresIn\":\"3600\"}");
            }
            if (url.StartsWith("https://securetoken.googleapis.com/v1/token"))
            {
                Assert.Contains("grant_type=refresh_token", body);
                return JsonResponse("{\"id_token\":\"fresh-id\",\"refresh_token\":\"fresh-refresh\",\"expires_in\":\"3600\",\"user_id\":\"uid-1\"}");
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        };
        var auth = new FirebaseAuthClient(Config(), url =>
        {
            Assert.StartsWith("https://accounts.google.com/o/oauth2/v2/auth?", url);
            var query = new Uri(url).Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2))
                .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p.Length > 1 ? p[1] : ""));
            pendingNonce = query["nonce"];
            string state = query["state"];
            string redirect = query["redirect_uri"];
            capturedVerifierChallenge = query["code_challenge"];
            _ = Task.Run(async () =>
            {
                using var client = new HttpClient();
                await client.GetAsync(redirect + "?code=test-code&state=" + Uri.EscapeDataString(state));
            });
            return Task.CompletedTask;
        }, handler);

        FirebaseSession session = await auth.SignInWithGoogleAsync();
        Assert.Equal("uid-1", session.Uid);
        Assert.Equal("user@example.com", session.Email);
        Assert.Equal("firebase-id", session.IdToken);
        Assert.Equal("firebase-refresh", session.RefreshToken);
        Assert.True(session.EmailVerified);

        FirebaseSession fresh = await auth.EnsureFreshAsync(session with { ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(-5) });
        Assert.Equal("fresh-id", fresh.IdToken);
        Assert.Equal("fresh-refresh", fresh.RefreshToken);
        Assert.Equal("user@example.com", fresh.Email);
        await Assert.ThrowsAsync<FirebaseAuthException>(() => auth.EnsureFreshAsync(session with { ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(-5), Uid = "other-uid" }));
    }

    [Fact]
    public async Task EnsureFreshKeepsSessionOnTransientErrorsAndFailsOnlyOnCredentials()
    {
        var handler = new FakeHandler();
        handler.Responder = (request, _) =>
        {
            if (request.RequestUri!.AbsoluteUri.StartsWith("https://securetoken.googleapis.com/v1/token"))
                return JsonResponse("{\"error\":{\"code\":503,\"message\":\"temporarily unavailable\"}}", 503);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        };
        var auth = new FirebaseAuthClient(Config(), _ => Task.CompletedTask, handler);
        var session = new FirebaseSession("uid-1", "user@example.com", "id", "refresh", DateTimeOffset.UtcNow.AddMinutes(-5), "User", true);

        // Transient server/quota errors must not be reported as a revoked refresh token (the session stays stored).
        FirebaseAuthException transient = await Assert.ThrowsAsync<FirebaseAuthException>(() => auth.EnsureFreshAsync(session));
        Assert.Equal(FirebaseAuthError.Network, transient.Code);

        handler.Responder = (request, _) =>
            JsonResponse("{\"error\":{\"code\":400,\"message\":\"INVALID_REFRESH_TOKEN\"}}", 400);
        FirebaseAuthException revoked = await Assert.ThrowsAsync<FirebaseAuthException>(() => auth.EnsureFreshAsync(session));
        Assert.Equal(FirebaseAuthError.RefreshFailed, revoked.Code);
    }

    [Fact]
    public async Task FirestoreClientEncodesDecodesAndMapsErrors()
    {
        var handler = new FakeHandler();
        var client = new FirestoreRestClient(Config(), handler);
        handler.Responder = (request, _) =>
        {
            if (request.Method == HttpMethod.Get && request.RequestUri!.ToString().EndsWith("/users/uid-1/sync/state"))
            {
                return JsonResponse("""
                {"name":"projects/demo-project/databases/(default)/documents/users/uid-1/sync/state",
                 "updateTime":"2026-12-25T10:00:00Z",
                 "fields":{"revision":{"integerValue":"3"},"format":{"stringValue":"typefixer-sync"},"flag":{"booleanValue":true},"meta":{"mapValue":{"fields":{"n":{"doubleValue":1.5}}}},"list":{"arrayValue":{"values":[{"stringValue":"x"},{"nullValue":null}]}}}}
                """);
            }
            if (request.Method == HttpMethod.Get && request.RequestUri!.ToString().EndsWith("/users/uid-2/sync/state"))
                return JsonResponse("{\"error\":{\"code\":403,\"status\":\"PERMISSION_DENIED\",\"message\":\"denied\"}}", 403);
            if (request.Method == HttpMethod.Get) return JsonResponse("{\"error\":{\"code\":404,\"message\":\"not found\"}}", 404);
            if (request.RequestUri!.ToString().EndsWith(":commit"))
                return JsonResponse("{\"commitTime\":\"2026-12-25T10:00:01Z\",\"writeResults\":[{\"updateTime\":\"2026-12-25T10:00:01.123Z\"}]}");
            return new HttpResponseMessage(HttpStatusCode.BadRequest);
        };
        FirestoreDocument? doc = await client.GetDocumentAsync("users/uid-1/sync/state", "id-token");
        Assert.NotNull(doc);
        Assert.Equal(3L, FirestoreValues.Long(doc!.Fields, "revision"));
        Assert.Equal("typefixer-sync", FirestoreValues.String(doc.Fields, "format"));
        Assert.True(FirestoreValues.Bool(doc.Fields, "flag"));
        var meta = Assert.IsType<Dictionary<string, object?>>(doc.Fields["meta"]);
        Assert.Equal(1.5, Convert.ToDouble(meta["n"]));
        var list = Assert.IsType<List<object?>>(doc.Fields["list"]);
        Assert.Equal("x", list[0]);
        Assert.Null(list[1]);
        Assert.Equal("Bearer id-token", handler.Requests[0].Auth);

        Assert.Null(await client.GetDocumentAsync("users/uid-1/sync/missing", "id-token"));
        FirebaseApiException denied = await Assert.ThrowsAsync<FirebaseApiException>(() => client.GetDocumentAsync("users/uid-2/sync/state", "id-token"));
        Assert.Equal(403, denied.StatusCode);
        Assert.Equal("PERMISSION_DENIED", denied.Status);

        var writes = new List<FirestoreWrite>
        {
            FirestoreWrite.Create("users/uid-1/sync/r1-0", new Dictionary<string, object?> { ["revision"] = 1L, ["data"] = "abc" }),
            FirestoreWrite.Update("users/uid-1/sync/state", new Dictionary<string, object?> { ["revision"] = 1L }, "2026-12-25T10:00:00Z"),
            FirestoreWrite.Delete("users/uid-1/sync/r0-0")
        };
        FirestoreCommitResult result = await client.CommitAsync(writes, "id-token");
        Assert.Equal("2026-12-25T10:00:01Z", result.CommitTime);
        string commitBody = handler.Requests.Last().Body!;
        using JsonDocument commitJson = JsonDocument.Parse(commitBody);
        JsonElement commitWrites = commitJson.RootElement.GetProperty("writes");
        JsonElement createPrecondition = commitWrites[0].GetProperty("currentDocument");
        Assert.False(createPrecondition.GetProperty("exists").GetBoolean());
        Assert.False(createPrecondition.TryGetProperty("updateTime", out _));
        JsonElement updatePrecondition = commitWrites[1].GetProperty("currentDocument");
        Assert.Equal("2026-12-25T10:00:00Z", updatePrecondition.GetProperty("updateTime").GetString());
        Assert.False(updatePrecondition.TryGetProperty("exists", out _));
        Assert.Equal("projects/demo-project/databases/(default)/documents/users/uid-1/sync/r0-0", commitWrites[2].GetProperty("delete").GetString());
        foreach (JsonElement write in commitWrites.EnumerateArray())
        {
            if (!write.TryGetProperty("currentDocument", out JsonElement precondition)) continue;
            Assert.False(precondition.TryGetProperty("exists", out _) && precondition.TryGetProperty("updateTime", out _));
        }
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetDocumentAsync("../evil/doc", "id-token"));
    }

    [Fact]
    public async Task AiServiceEnforcesConsentValidationAndProviders()
    {
        var handler = new FakeHandler();
        var ai = new AiService(Config(), handler);
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize = (_, _) => Task.FromResult<FirebaseSession?>(
            new FirebaseSession("uid-1", "u@example.com", "id-token", "refresh", DateTimeOffset.UtcNow.AddHours(1)));
        var cloud = new AiProviderSettings("cloud", null, "gemini-3.8-flash", ConsentGranted: true);
        var noConsent = cloud with { ConsentGranted = false };

        Assert.Equal(AiError.ConsentRequired, (await Assert.ThrowsAsync<AiException>(() =>
            ai.RunAsync(new AiRequest(AiTasks.Translate, "سلام", "en"), noConsent, authorize))).Code);
        Assert.Equal(AiError.InvalidInput, (await Assert.ThrowsAsync<AiException>(() =>
            ai.RunAsync(new AiRequest(AiTasks.Translate, "   ", "en"), cloud, authorize))).Code);
        Assert.Equal(AiError.InvalidInput, (await Assert.ThrowsAsync<AiException>(() =>
            ai.RunAsync(new AiRequest("evil", "text"), cloud, authorize))).Code);
        Assert.Equal(AiError.InputLimit, (await Assert.ThrowsAsync<AiException>(() =>
            ai.RunAsync(new AiRequest(AiTasks.Translate, new string('a', AiPromptBuilder.MaxTotalChars + 1), "en"), cloud, authorize))).Code);
        Assert.Equal(AiError.InvalidInput, (await Assert.ThrowsAsync<AiException>(() =>
            ai.RunAsync(new AiRequest(AiTasks.Translate, "text", "en-US"), cloud, authorize))).Code);
        Assert.Equal(AiError.MissingKey, (await Assert.ThrowsAsync<AiException>(() =>
            ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"), new AiProviderSettings("byok", "", "gemini-3.8-flash", true), authorize))).Code);

        handler.Responder = (request, body) =>
        {
            string url = request.RequestUri!.ToString();
            if (url == Config().FunctionsUrl)
            {
                Assert.Equal("Bearer id-token", handler.Requests.Last().Auth);
                Assert.Contains("\"task\":\"translate\"", body);
                Assert.Contains("\"targetLanguage\":\"en\"", body);
                return JsonResponse("{\"text\":\"Hello\",\"model\":\"gemini-3.8-flash\"}");
            }
            if (url.StartsWith("https://generativelanguage.googleapis.com/v1beta/models/gemini-3.8-flash:generateContent"))
            {
                Assert.Equal("user-key-12345", handler.Requests.Last().ApiKey);
                Assert.Contains("Summarize", body);
                return JsonResponse("{\"modelVersion\":\"gemini-3.8-flash\",\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Summary\"}]}}]}");
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        };
        AiResponse translated = await ai.RunAsync(new AiRequest(AiTasks.Translate, "سلام", "en"), cloud, authorize);
        Assert.Equal("Hello", translated.Text);
        Assert.Equal("cloud", translated.Provider);
        AiResponse summarized = await ai.RunAsync(new AiRequest(AiTasks.Summarize, "متن بلند"),
            new AiProviderSettings("byok", "user-key-12345", "gemini-3.8-flash", true), authorize);
        Assert.Equal("Summary", summarized.Text);
        Assert.Equal("gemini", summarized.Provider);

        handler.Responder = (_, _) => JsonResponse("{\"error\":{\"message\":\"daily quota\"}}", 429);
        Assert.Equal(AiError.QuotaExceeded, (await Assert.ThrowsAsync<AiException>(() =>
            ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"), cloud, authorize))).Code);
        Assert.Equal("gemini-3.5-flash-lite", AiService.NormalizeModel("bad model name!"));
        Assert.Equal("gemini-3.5-flash-lite", AiService.NormalizeModel(" gemini-3.5-flash-lite "));
        Assert.Equal("openai/gpt-4o-mini", AiService.NormalizeModel(" openai/gpt-4o-mini "));
        Assert.Equal("llama3.1:8b", AiService.NormalizeModel("llama3.1:8b"));
        Assert.Equal("", ByokKeyStore.NormalizeKey("short key"));
        Assert.Equal("AIzaValidKey1234567890", ByokKeyStore.NormalizeKey(" AIzaValidKey1234567890 "));
        Assert.Equal("AIzaValidKey1234567890", ByokKeyStore.NormalizeKey("AIzaValidKey1234567890\u200c\n"));
        Assert.Equal("", ByokKeyStore.NormalizeKey("AIzaValid Key 1234567890"));
    }

    [Fact]
    public void ByokKeyStoreStoresKeysPerProvider()
    {
        string dir = Path.Combine(Path.GetTempPath(), "typefixer-key-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string? previous = AppPaths.DataOverride;
        try
        {
            AppPaths.DataOverride = dir;
            Assert.True(ByokKeyStore.Save("gemini", "AIzaGeminiKey1234567890"));
            Assert.True(ByokKeyStore.Save("openai", "sk-openai-key-1234567890"));
            Assert.Equal("AIzaGeminiKey1234567890", ByokKeyStore.Load("gemini"));
            Assert.Equal("sk-openai-key-1234567890", ByokKeyStore.Load("openai"));
            Assert.Null(ByokKeyStore.Load("groq"));
            ByokKeyStore.Delete("openai");
            Assert.Null(ByokKeyStore.Load("openai"));
            Assert.Equal("AIzaGeminiKey1234567890", ByokKeyStore.Load("gemini"));
        }
        finally
        {
            AppPaths.DataOverride = previous;
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void AiProvidersCatalogIsFixedAndNormalizesLegacyIds()
    {
        Assert.Equal(AiProviders.All.Count, AiProviders.All.Select(p => p.Id).Distinct().Count());
        foreach (AiProviderPreset preset in AiProviders.All)
        {
            Assert.True(Uri.TryCreate(preset.BaseUrl, UriKind.Absolute, out Uri? uri), preset.Id);
            bool loopback = uri!.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
            Assert.True(uri.Scheme == Uri.UriSchemeHttps || (preset.Id == "ollama" && loopback && uri.Scheme == Uri.UriSchemeHttp), preset.Id);
            Assert.StartsWith("AiProvider", preset.NameKey);
            Assert.False(string.IsNullOrWhiteSpace(preset.DefaultModel), preset.Id);
        }
        Assert.True(AiProviders.Find("ollama")!.RequiresKey == false);
        Assert.True(AiProviders.Find("deepseek")!.SupportsVision == false);
        Assert.Equal("gemini", AiProviders.Resolve("byok").Id);
        Assert.Equal("gemini", AiProviders.Resolve("nonsense").Id);
        Assert.Equal("cloud", AiProviders.NormalizeId("cloud", cloudAvailable: true));
        Assert.Equal("gemini", AiProviders.NormalizeId("cloud", cloudAvailable: false));
        Assert.Equal("gemini", AiProviders.NormalizeId("byok", cloudAvailable: true));
        Assert.Equal("openai", AiProviders.NormalizeId(" OpenAI ", cloudAvailable: false));
        Assert.Equal("gemini", AiProviders.NormalizeId(null, cloudAvailable: true));
        Assert.False(FirebaseConfig.Create("demo-project", "AIzaFAKEKEY1234567890").CloudAiAvailable);
        Assert.True(Config().CloudAiAvailable);
    }

    [Fact]
    public void SettingsNormalizeMigratesLegacyProvider()
    {
        AppSettings legacyByok = TypeFlow.Core.SettingsStore.Normalize(new AppSettings { AiProvider = "byok" });
        Assert.Equal("gemini", legacyByok.AiProvider);
        AppSettings legacyCloud = TypeFlow.Core.SettingsStore.Normalize(new AppSettings { AiProvider = "cloud" });
        Assert.Equal("gemini", legacyCloud.AiProvider);
        AppSettings unknown = TypeFlow.Core.SettingsStore.Normalize(new AppSettings { AiProvider = "mystery" });
        Assert.Equal("gemini", unknown.AiProvider);
        AppSettings removedMistral = TypeFlow.Core.SettingsStore.Normalize(new AppSettings
        {
            AiProvider = "mistral",
            AiByokModel = "ministral-3-8b-25-12"
        });
        Assert.Equal("gemini", removedMistral.AiProvider);
        Assert.Equal("gemini-3.5-flash-lite", removedMistral.AiByokModel);
        AppSettings removedOpenCode = TypeFlow.Core.SettingsStore.Normalize(new AppSettings
        {
            AiProvider = "opencode-go",
            AiByokModel = "kimi-k3"
        });
        Assert.Equal("gemini", removedOpenCode.AiProvider);
        Assert.Equal("gemini-3.5-flash-lite", removedOpenCode.AiByokModel);
        AppSettings openAi = TypeFlow.Core.SettingsStore.Normalize(new AppSettings { AiProvider = "openai", AiByokModel = "bad model!" });
        Assert.Equal("openai", openAi.AiProvider);
        Assert.Equal("gpt-5.4-mini", openAi.AiByokModel);
        AppSettings openAiSlash = TypeFlow.Core.SettingsStore.Normalize(new AppSettings { AiProvider = "openrouter", AiByokModel = "openai/gpt-4o-mini" });
        Assert.Equal("openai/gpt-4o-mini", openAiSlash.AiByokModel);
    }

    [Fact]
    public async Task AiServiceOpenAiCompatibleTextAndVision()
    {
        var handler = new FakeHandler();
        var ai = new AiService(Config(), handler);
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize = (_, _) => Task.FromResult<FirebaseSession?>(null);
        var openAi = new AiProviderSettings("openai", "sk-user-key-123456", "gpt-5.4-mini", ConsentGranted: true);
        handler.Responder = (request, body) =>
        {
            Assert.Equal("https://api.openai.com/v1/chat/completions", request.RequestUri!.ToString());
            Assert.Equal("Bearer sk-user-key-123456", handler.Requests.Last().Auth);
            Assert.Contains("\"model\":\"gpt-5.4-mini\"", body);
            Assert.Contains("\"role\":\"system\"", body);
            Assert.DoesNotContain("temperature", body);
            if (body!.Contains("image_url"))
            {
                Assert.Contains("data:image/png;base64,", body);
                return JsonResponse("{\"model\":\"gpt-5.4-mini\",\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":[{\"type\":\"text\",\"text\":\"Extracted text\"}]}}]}");
            }
            return JsonResponse("{\"model\":\"gpt-5.4-mini-2026-03-17\",\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"Translated\"}}]}");
        };
        AiResponse translated = await ai.RunAsync(new AiRequest(AiTasks.Translate, "سلام", "en"), openAi, authorize);
        Assert.Equal("Translated", translated.Text);
        Assert.Equal("openai", translated.Provider);
        Assert.Equal("gpt-5.4-mini-2026-03-17", translated.Model);

        byte[] png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };
        AiResponse vision = await ai.RunImageAsync(new AiVisionRequest(png, "fa+en"), openAi, authorize);
        Assert.Equal("Extracted text", vision.Text);
        string lastBody = handler.Requests.Last().Body!;
        Assert.Contains("Persian (Farsi), English", lastBody);

        var deepSeek = openAi with { Provider = "deepseek", Model = "deepseek-chat" };
        int before = handler.Requests.Count;
        Assert.Equal(AiError.VisionUnsupported, (await Assert.ThrowsAsync<AiException>(() =>
            ai.RunImageAsync(new AiVisionRequest(png), deepSeek, authorize))).Code);
        Assert.Equal(AiError.VisionUnsupported, (await Assert.ThrowsAsync<AiException>(() =>
            ai.RunImageAsync(new AiVisionRequest(png), openAi with { Provider = "cloud" }, authorize))).Code);
        Assert.Equal(AiError.InvalidInput, (await Assert.ThrowsAsync<AiException>(() =>
            ai.RunImageAsync(new AiVisionRequest(new byte[] { 1, 2, 3 }), openAi, authorize))).Code);
        Assert.Equal(before, handler.Requests.Count);

        // Even when a stored key is passed in, Ollama (keyless, local HTTP) must not receive it.
        var ollama = new AiProviderSettings("ollama", "sk-user-key-123456", "llama3.2-vision", ConsentGranted: true);
        handler.Responder = (request, body) =>
        {
            Assert.Equal("http://localhost:11434/v1/chat/completions", request.RequestUri!.ToString());
            Assert.Null(handler.Requests.Last().Auth);
            return JsonResponse("{\"model\":\"llama3.2-vision\",\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"Local\"}}]}");
        };
        Assert.Equal("Local", (await ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"), ollama, authorize)).Text);
        Assert.Equal(AiError.MissingKey, (await Assert.ThrowsAsync<AiException>(() =>
            ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"), openAi with { ByokKey = "" }, authorize))).Code);
    }

    [Fact]
    public async Task AiServiceMapsProviderErrors()
    {
        var handler = new FakeHandler();
        var ai = new AiService(Config(), handler);
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize = (_, _) => Task.FromResult<FirebaseSession?>(
            new FirebaseSession("uid-1", "u@example.com", "id-token", "refresh", DateTimeOffset.UtcNow.AddHours(1)));
        var openAi = new AiProviderSettings("openai", "sk-user-key-123456", "gpt-5.4-mini", ConsentGranted: true);
        var gemini = new AiProviderSettings("gemini", "AIzaValidKey1234567890", "gemini-3.5-flash-lite", ConsentGranted: true);
        var request = new AiRequest(AiTasks.Summarize, "text");

        async Task<AiError> ErrorFor(AiProviderSettings settings, HttpResponseMessage response)
        {
            handler.Responder = (_, _) => response;
            return (await Assert.ThrowsAsync<AiException>(() => ai.RunAsync(request, settings, authorize))).Code;
        }

        Assert.Equal(AiError.MissingKey, await ErrorFor(openAi, JsonResponse("{\"error\":{\"message\":\"Incorrect API key provided\"}}", 401)));
        Assert.Equal(AiError.ModelNotFound, await ErrorFor(openAi, JsonResponse("{\"error\":{\"message\":\"The model `x` does not exist\"}}", 404)));
        Assert.Equal(AiError.ProviderUnavailable, await ErrorFor(openAi, JsonResponse("{\"error\":{\"message\":\"overloaded\"}}", 503)));
        Assert.Equal(AiError.QuotaExceeded, await ErrorFor(openAi, JsonResponse("{\"error\":{\"message\":\"rate limit\"}}", 429)));
        Assert.Equal(AiError.RegionBlocked, await ErrorFor(openAi, JsonResponse("{\"error\":{\"message\":\"Country, region, or territory not supported\"}}", 403)));
        Assert.Equal(AiError.VisionUnsupported, await ErrorFor(openAi, JsonResponse("{\"error\":{\"message\":\"This model does not support image input\"}}", 400)));
        Assert.Equal(AiError.InputTooLong, await ErrorFor(openAi, JsonResponse("{\"error\":{\"message\":\"context length exceeded\"}}", 400)));
        Assert.Equal(AiError.ProviderRejected, await ErrorFor(openAi, JsonResponse("{\"error\":{\"message\":\"invalid parameter name\"}}", 400)));
        Assert.Equal(AiError.QuotaExceeded, await ErrorFor(openAi, JsonResponse("{\"error\":{\"message\":\"rate limit exceeded: tokens per minute (TPM)\"}}", 400)));

        Assert.Equal(AiError.MissingKey, await ErrorFor(gemini, JsonResponse("{\"error\":{\"code\":400,\"message\":\"API key not valid. Please pass a valid API key.\",\"status\":\"INVALID_ARGUMENT\"}}", 400)));
        Assert.Equal(AiError.RegionBlocked, await ErrorFor(gemini, JsonResponse("{\"error\":{\"code\":400,\"message\":\"User location is not supported for the API use.\",\"status\":\"FAILED_PRECONDITION\"}}", 400)));
        Assert.Equal(AiError.ModelNotFound, await ErrorFor(gemini, JsonResponse("{\"error\":{\"code\":404,\"message\":\"models/foo is not found\"}}", 404)));
        Assert.Equal(AiError.ProviderUnavailable, await ErrorFor(gemini, JsonResponse("{\"error\":{\"code\":503,\"message\":\"The model is overloaded\"}}", 503)));

        handler.Responder = (_, _) => JsonResponse("{\"error\":{\"message\":\"not found\"}}", 404);
        Assert.Equal(AiError.CloudUnavailable, (await Assert.ThrowsAsync<AiException>(() =>
            ai.RunAsync(request, new AiProviderSettings("cloud", null, "gemini-3.5-flash-lite", true), authorize))).Code);

        var notDeployed = FirebaseConfig.Create("demo-project", "AIzaFAKEKEY1234567890");
        var aiNoFunction = new AiService(notDeployed, handler);
        Assert.Equal(AiError.CloudUnavailable, (await Assert.ThrowsAsync<AiException>(() =>
            aiNoFunction.RunAsync(request, new AiProviderSettings("cloud", null, "gemini-3.5-flash-lite", true), authorize))).Code);

        handler.Responder = (_, _) => throw new TaskCanceledException("timeout");
        Assert.Equal(AiError.Timeout, (await Assert.ThrowsAsync<AiException>(() => ai.RunAsync(request, openAi, authorize))).Code);
    }

    [Fact]
    public async Task AiServiceFirebaseAiProtocolTextVisionAndErrors()
    {
        var handler = new FakeHandler();
        var ai = new AiService(Config(), handler);
        string token = "token-one";
        int forceCalls = 0;
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize = (force, _) =>
        {
            if (force) { forceCalls++; token = "token-two"; }
            return Task.FromResult<FirebaseSession?>(new FirebaseSession("uid-1", "user@example.com", token, "refresh-1", DateTimeOffset.UtcNow.AddHours(1)));
        };
        var firebase = new AiProviderSettings("firebase", null, "gemini-3.5-flash-lite", ConsentGranted: true);
        handler.Responder = (request, body) =>
        {
            Assert.Equal("https://firebasevertexai.googleapis.com/v1beta/projects/demo-project/models/gemini-3.5-flash-lite:generateContent",
                request.RequestUri!.ToString());
            Assert.Equal("AIzaFAKEKEY1234567890", handler.Requests.Last().ApiKey);
            Assert.Equal("Firebase " + token, handler.Requests.Last().Auth);
            Assert.Contains("\"systemInstruction\"", body);
            if (body!.Contains("inlineData"))
            {
                Assert.Contains("image/png", body);
                return JsonResponse("{\"modelVersion\":\"gemini-3.5-flash-lite\",\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Extracted by Firebase\"}]}}]}");
            }
            return JsonResponse("{\"modelVersion\":\"gemini-3.5-flash-lite-001\",\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Translated by Firebase\"}]}}]}");
        };
        AiResponse translated = await ai.RunAsync(new AiRequest(AiTasks.Translate, "سلام", "en"), firebase, authorize);
        Assert.Equal("Translated by Firebase", translated.Text);
        Assert.Equal("firebase", translated.Provider);
        Assert.Equal("gemini-3.5-flash-lite-001", translated.Model);
        byte[] png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };
        AiResponse vision = await ai.RunImageAsync(new AiVisionRequest(png, "fa+en"), firebase, authorize);
        Assert.Equal("Extracted by Firebase", vision.Text);

        // A 401 forces one token refresh and a retry with the fresh token.
        int calls = 0;
        handler.Responder = (_, _) => ++calls == 1
            ? JsonResponse("{\"error\":{\"code\":401,\"message\":\"Request had invalid authentication credentials.\",\"status\":\"UNAUTHENTICATED\"}}", 401)
            : JsonResponse("{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"OK after refresh\"}]}}]}");
        forceCalls = 0;
        token = "token-one";
        AiResponse refreshed = await ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"), firebase, authorize);
        Assert.Equal("OK after refresh", refreshed.Text);
        Assert.Equal(1, forceCalls);
        Assert.Equal("Firebase token-two", handler.Requests.Last().Auth);
        Assert.Equal(2, calls);

        async Task<AiError> ErrorFor(string json, int status)
        {
            handler.Responder = (_, _) => JsonResponse(json, status);
            return (await Assert.ThrowsAsync<AiException>(() =>
                ai.RunAsync(new AiRequest(AiTasks.Translate, "سلام", "en"), firebase, authorize))).Code;
        }
        Assert.Equal(AiError.ServiceNotEnabled, await ErrorFor(
            "{\"error\":{\"code\":403,\"message\":\"Permission denied on the service.\",\"status\":\"PERMISSION_DENIED\",\"details\":[{\"reason\":\"ACCESS_DENIED\",\"metadata\":{\"service\":\"firebasevertexai.googleapis.com\"}}]}}", 403));
        Assert.Equal(AiError.ServiceNotEnabled, await ErrorFor(
            "{\"error\":{\"code\":403,\"message\":\"Firebase AI Logic API has not been used in project 1 before or it is disabled.\",\"status\":\"PERMISSION_DENIED\",\"details\":[{\"reason\":\"SERVICE_DISABLED\"}]}}", 403));
        Assert.Equal(AiError.AuthRequired, await ErrorFor("{\"error\":{\"code\":401,\"message\":\"UNAUTHENTICATED\"}}", 401));
        Assert.Equal(AiError.QuotaExceeded, await ErrorFor("{\"error\":{\"code\":429,\"message\":\"Resource exhausted\"}}", 429));
        Assert.Equal(AiError.ModelNotFound, await ErrorFor("{\"error\":{\"code\":404,\"message\":\"models/x is not found\"}}", 404));
        Assert.Equal(AiError.RegionBlocked, await ErrorFor("{\"error\":{\"code\":400,\"message\":\"User location is not supported for the API use.\",\"status\":\"FAILED_PRECONDITION\"}}", 400));
        Assert.Equal(AiError.ProviderUnavailable, await ErrorFor("{\"error\":{\"code\":503,\"message\":\"busy\"}}", 503));

        Func<bool, CancellationToken, Task<FirebaseSession?>> nobody = (_, _) => Task.FromResult<FirebaseSession?>(null);
        Assert.Equal(AiError.AuthRequired, (await Assert.ThrowsAsync<AiException>(() =>
            ai.RunAsync(new AiRequest(AiTasks.Translate, "a", "en"), firebase, nobody))).Code);

        var unconfigured = new AiService(FirebaseConfig.Create("", ""), handler);
        Assert.Equal(AiError.NotConfigured, (await Assert.ThrowsAsync<AiException>(() =>
            unconfigured.RunAsync(new AiRequest(AiTasks.Translate, "a", "en"), firebase, authorize))).Code);
    }

    [Fact]
    public async Task AiServiceFirebaseAppCheckExchangesCachesAndRetries()
    {
        const string debugToken = "ff8c1111-2222-4333-8444-555566669860";
        FirebaseClientConfig cfg = FirebaseConfig.Create(
            "demo-project", "AIzaFAKEKEY1234567890", "123456789012-abcdefghijklmnopqrstuvwxyz.apps.googleusercontent.com",
            null, null, null, false, "1:634632984571:web:6ce39d63a258f16db8dd5e", debugToken);
        Assert.True(cfg.AppCheckConfigured);
        Assert.Equal("634632984571", cfg.AppCheckProjectNumber);
        Assert.False(FirebaseConfig.Create("demo-project", "AIzaFAKEKEY1234567890").AppCheckConfigured);
        Assert.False(FirebaseConfig.Create("demo-project", "AIzaFAKEKEY1234567890", null, null, null, null, false, "bad", debugToken).AppCheckConfigured);
        Assert.False(FirebaseConfig.Create("demo-project", "AIzaFAKEKEY1234567890", null, null, null, null, false,
            "1:634632984571:web:6ce39d63a258f16db8dd5e", "not-a-uuid").AppCheckConfigured);

        var handler = new FakeHandler();
        var ai = new AiService(cfg, handler);
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize = (_, _) =>
            Task.FromResult<FirebaseSession?>(new FirebaseSession("uid-1", "user@example.com", "id-token-1", "refresh-1", DateTimeOffset.UtcNow.AddHours(1)));
        var firebase = new AiProviderSettings("firebase", null, "gemini-3.5-flash-lite", ConsentGranted: true);
        int exchangeCalls = 0;
        int aiCalls = 0;
        int appCheckFailuresLeft = 0;
        handler.Responder = (request, body) =>
        {
            string url = request.RequestUri!.ToString();
            if (url.Contains("exchangeDebugToken"))
            {
                exchangeCalls++;
                Assert.Equal("https://content-firebaseappcheck.googleapis.com/v1/projects/634632984571/apps/1:634632984571:web:6ce39d63a258f16db8dd5e:exchangeDebugToken?key=AIzaFAKEKEY1234567890", url);
                Assert.Equal("POST", request.Method.Method);
                Assert.Contains("\"debug_token\":\"" + debugToken + "\"", body);
                return JsonResponse("{\"token\":\"appcheck-token-" + exchangeCalls + "\",\"ttl\":\"3600s\"}");
            }
            aiCalls++;
            if (appCheckFailuresLeft > 0)
            {
                appCheckFailuresLeft--;
                return JsonResponse("{\"error\":{\"code\":401,\"message\":\"Firebase App Check token is invalid.\",\"status\":\"UNAUTHENTICATED\"}}", 401);
            }
            return JsonResponse("{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"OK\"}]}}]}");
        };

        AiResponse first = await ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"), firebase, authorize);
        Assert.Equal("OK", first.Text);
        Assert.Equal(1, exchangeCalls);
        Assert.Equal("appcheck-token-1", handler.Requests.Last().AppCheck);
        AiResponse second = await ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"), firebase, authorize);
        Assert.Equal("OK", second.Text);
        Assert.Equal(1, exchangeCalls);
        Assert.Equal(2, aiCalls);

        // A 401 App Check rejection forces a fresh exchange and a retry with the new token.
        appCheckFailuresLeft = 1;
        AiResponse third = await ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"), firebase, authorize);
        Assert.Equal("OK", third.Text);
        Assert.Equal(2, exchangeCalls);
        Assert.Equal("appcheck-token-2", handler.Requests.Last().AppCheck);
        Assert.Equal(4, aiCalls);

        // A failed exchange maps to AppCheckFailed (and never sends the AI request).
        handler.Responder = (_, _) => JsonResponse("{\"error\":{\"code\":400,\"message\":\"Invalid debug token\"}}", 400);
        var fresh = new AiService(cfg, handler);
        Assert.Equal(AiError.AppCheckFailed, (await Assert.ThrowsAsync<AiException>(() =>
            fresh.RunAsync(new AiRequest(AiTasks.Summarize, "text"), firebase, authorize))).Code);

        // Without App Check configuration no exchange happens and an App Check 401 maps to AppCheckFailed.
        var handler2 = new FakeHandler();
        handler2.Responder = (_, _) => JsonResponse("{\"error\":{\"code\":401,\"message\":\"Firebase App Check token is invalid.\",\"status\":\"UNAUTHENTICATED\"}}", 401);
        var noAppCheck = new AiService(FirebaseConfig.Create("demo-project", "AIzaFAKEKEY1234567890"), handler2);
        Assert.Equal(AiError.AppCheckFailed, (await Assert.ThrowsAsync<AiException>(() =>
            noAppCheck.RunAsync(new AiRequest(AiTasks.Summarize, "text"), firebase, authorize))).Code);
        Assert.DoesNotContain(handler2.Requests, r => r.Url.Contains("exchangeDebugToken"));
        Assert.Null(handler2.Requests.Last().AppCheck);
    }

    [Fact]
    public async Task AiServiceCloudFunctionSendsAndRetriesAppCheck()
    {
        const string debugToken = "ff8c1111-2222-4333-8444-555566668860";
        FirebaseClientConfig cfg = FirebaseConfig.Create(
            "demo-project", "AIzaFAKEKEY1234567890", null, null, "us-central1", null, true,
            "1:634632984571:web:6ce39d63a258f16db8dd5e", debugToken);
        Assert.True(cfg.AppCheckConfigured);
        var handler = new FakeHandler();
        var ai = new AiService(cfg, handler);
        var cloud = new AiProviderSettings("cloud", null, "gemini-3.5-flash-lite", ConsentGranted: true);
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize = (_, _) =>
            Task.FromResult<FirebaseSession?>(new FirebaseSession("uid-1", "user@example.com", "id-token-1", "refresh-1", DateTimeOffset.UtcNow.AddHours(1)));
        int exchangeCalls = 0;
        int cloudCalls = 0;
        bool failAppCheckOnce = false;
        handler.Responder = (request, body) =>
        {
            string url = request.RequestUri!.ToString();
            if (url.Contains("exchangeDebugToken"))
            {
                exchangeCalls++;
                return JsonResponse("{\"token\":\"appcheck-cloud-" + exchangeCalls + "\",\"ttl\":\"3600s\"}");
            }
            cloudCalls++;
            if (failAppCheckOnce)
            {
                failAppCheckOnce = false;
                return JsonResponse("{\"error\":{\"code\":\"app_check_required\",\"message\":\"Firebase App Check token is required.\"}}", 401);
            }
            return JsonResponse("{\"text\":\"OK\",\"model\":\"gemini-3.5-flash-lite\"}");
        };

        AiResponse first = await ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"), cloud, authorize);
        Assert.Equal("OK", first.Text);
        Assert.Equal(1, exchangeCalls);
        Assert.Equal(1, cloudCalls);
        Assert.Equal("appcheck-cloud-1", handler.Requests.Last().AppCheck);

        failAppCheckOnce = true;
        AiResponse second = await ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"), cloud, authorize);
        Assert.Equal("OK", second.Text);
        Assert.Equal(2, exchangeCalls);
        Assert.Equal(3, cloudCalls);
        Assert.Equal("appcheck-cloud-2", handler.Requests.Last().AppCheck);

        var noCheckHandler = new FakeHandler();
        noCheckHandler.Responder = (_, _) =>
            JsonResponse("{\"error\":{\"code\":\"app_check_required\",\"message\":\"Firebase App Check token is required.\"}}", 401);
        var noCheck = new AiService(FirebaseConfig.Create("demo-project", "AIzaFAKEKEY1234567890", null, null, null, null, true), noCheckHandler);
        Assert.Equal(AiError.AppCheckFailed, (await Assert.ThrowsAsync<AiException>(() =>
            noCheck.RunAsync(new AiRequest(AiTasks.Summarize, "text"), cloud, authorize))).Code);
        Assert.DoesNotContain(noCheckHandler.Requests, r => r.Url.Contains("exchangeDebugToken"));
    }

    [Fact]
    public async Task AiServiceFirebaseSignedOutFailsWithoutAppCheckExchange()
    {
        const string debugToken = "ff8c1111-2222-4333-8444-555566669860";
        FirebaseClientConfig cfg = FirebaseConfig.Create(
            "demo-project", "AIzaFAKEKEY1234567890", "123456789012-abcdefghijklmnopqrstuvwxyz.apps.googleusercontent.com",
            null, null, null, false, "1:634632984571:web:6ce39d63a258f16db8dd5e", debugToken);
        var handler = new FakeHandler();
        var ai = new AiService(cfg, handler);
        var firebase = new AiProviderSettings("firebase", null, "gemini-3.5-flash-lite", ConsentGranted: true);
        Func<bool, CancellationToken, Task<FirebaseSession?>> signedOut = (_, _) => Task.FromResult<FirebaseSession?>(null);

        // Signed out: the sign-in error must arrive without any network call (no App Check exchange).
        AiException ex = await Assert.ThrowsAsync<AiException>(() =>
            ai.RunAsync(new AiRequest(AiTasks.Translate, "سلام", "en"), firebase, signedOut));
        Assert.Equal(AiError.AuthRequired, ex.Code);
        Assert.Empty(handler.Requests);

        byte[] png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };
        AiException vision = await Assert.ThrowsAsync<AiException>(() =>
            ai.RunImageAsync(new AiVisionRequest(png, "fa+en"), firebase, signedOut));
        Assert.Equal(AiError.AuthRequired, vision.Code);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task AiServiceListModelsGeminiOpenAiAndOllama()
    {
        var handler = new FakeHandler();
        var ai = new AiService(Config(), handler);

        // Gemini: GET /models?pageSize=1000 with x-goog-api-key, follows nextPageToken, strips the
        // models/ prefix and keeps every returned model (including embedding/TTS), sorted and deduped.
        handler.Responder = (request, _) =>
        {
            string url = request.RequestUri!.ToString();
            Assert.Equal("GET", request.Method.Method);
            Assert.Equal("AIzaFAKEKEY1234567890", handler.Requests.Last().ApiKey);
            Assert.Null(handler.Requests.Last().Auth);
            if (url.Contains("pageToken=p2"))
                return JsonResponse("{\"models\":[{\"name\":\"models/gemini-2.5-pro\"},{\"name\":\"models/gemini-2.5-flash\"}]}");
            Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models?pageSize=1000", url);
            return JsonResponse("{\"nextPageToken\":\"p2\",\"models\":[{\"name\":\"models/text-embedding-004\",\"supportedGenerationMethods\":[\"embedContent\"]},{\"name\":\"models/gemini-2.5-flash-tts\"},{\"name\":\"models/gemini-2.5-flash\"},{\"name\":\"models/gemini-2.5-flash\"},{\"name\":\"bad id with spaces\"}]}");
        };
        IReadOnlyList<string> gemini = await ai.ListModelsAsync("gemini", "AIzaFAKEKEY1234567890");
        Assert.Equal(new[] { "gemini-2.5-flash", "gemini-2.5-flash-tts", "gemini-2.5-pro", "text-embedding-004" }, gemini);
        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, r => Assert.Equal("GET", r.Method));

        // OpenAI-compatible: GET {base}/models with Bearer, raw data[].id ids.
        handler.Requests.Clear();
        handler.Responder = (request, _) =>
        {
            Assert.Equal("https://api.openai.com/v1/models", request.RequestUri!.ToString());
            Assert.Equal("GET", request.Method.Method);
            return JsonResponse("{\"object\":\"list\",\"data\":[{\"id\":\"gpt-5.4-mini\"},{\"id\":\"text-embedding-3-small\"},{\"id\":\"gpt-5.4-mini\"},{\"id\":\"a b\"},{\"id\":\"gpt-4o\"}]}");
        };
        IReadOnlyList<string> openai = await ai.ListModelsAsync("openai", "sk-test-key-123456");
        Assert.Equal(new[] { "gpt-4o", "gpt-5.4-mini", "text-embedding-3-small" }, openai);
        Assert.Equal("Bearer sk-test-key-123456", handler.Requests.Last().Auth);

        // Ollama: keyless, no Authorization header.
        handler.Requests.Clear();
        handler.Responder = (request, _) =>
        {
            Assert.Equal("http://localhost:11434/v1/models", request.RequestUri!.ToString());
            Assert.Equal("GET", request.Method.Method);
            return JsonResponse("{\"object\":\"list\",\"data\":[{\"id\":\"llama3.1:latest\"},{\"id\":\"qwen2.5:7b\"}]}");
        };
        IReadOnlyList<string> ollama = await ai.ListModelsAsync("ollama", null);
        Assert.Equal(new[] { "llama3.1:latest", "qwen2.5:7b" }, ollama);
        Assert.Null(handler.Requests.Last().Auth);

        // Pure helpers: native Ollama /api/tags shape and the 1000-model cap.
        Assert.Equal(new[] { "llama3.1:latest", "qwen2.5:7b" },
            AiModelList.ParseOpenAi("{\"models\":[{\"name\":\"llama3.1:latest\"},{\"name\":\"qwen2.5:7b\"},{\"name\":\"llama3.1:latest\"}]}"));
        Assert.Equal(1000, AiModelList.Clean(Enumerable.Range(0, 1205).Select(i => (string?)("model-" + i.ToString("0000")))).Count);

        // Non-BYOK providers have no public list endpoint; key-requiring providers need a key.
        Assert.Equal(AiError.InvalidInput, (await Assert.ThrowsAsync<AiException>(() => ai.ListModelsAsync("cloud", "k"))).Code);
        Assert.Equal(AiError.InvalidInput, (await Assert.ThrowsAsync<AiException>(() => ai.ListModelsAsync("firebase", null))).Code);
        Assert.Equal(AiError.MissingKey, (await Assert.ThrowsAsync<AiException>(() => ai.ListModelsAsync("openai", "  "))).Code);

        // Error mapping reuses the provider mappers.
        handler.Responder = (_, _) => JsonResponse("{\"error\":{\"message\":\"Incorrect API key provided\",\"type\":\"invalid_request_error\"}}", 401);
        Assert.Equal(AiError.MissingKey, (await Assert.ThrowsAsync<AiException>(() => ai.ListModelsAsync("openai", "sk-test-key-123456"))).Code);
        handler.Responder = (_, _) => JsonResponse("{\"error\":{\"message\":\"API key not valid\",\"status\":\"INVALID_ARGUMENT\"}}", 400);
        Assert.Equal(AiError.MissingKey, (await Assert.ThrowsAsync<AiException>(() => ai.ListModelsAsync("gemini", "AIzaFAKEKEY1234567890"))).Code);
        handler.Responder = (_, _) => JsonResponse("{\"error\":{\"message\":\"Resource exhausted\"}}", 429);
        Assert.Equal(AiError.QuotaExceeded, (await Assert.ThrowsAsync<AiException>(() => ai.ListModelsAsync("openai", "sk-test-key-123456"))).Code);
        handler.Responder = (_, _) => JsonResponse("not json");
        Assert.Equal(AiError.ProviderError, (await Assert.ThrowsAsync<AiException>(() => ai.ListModelsAsync("groq", "gsk-test-key-123456"))).Code);
        handler.Responder = (_, _) => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[4 * 1024 * 1024 + 10]) };
        Assert.Equal(AiError.ProviderError, (await Assert.ThrowsAsync<AiException>(() => ai.ListModelsAsync("groq", "gsk-test-key-123456"))).Code);
        handler.Responder = (_, _) => throw new HttpRequestException("connection refused");
        Assert.Equal(AiError.Network, (await Assert.ThrowsAsync<AiException>(() => ai.ListModelsAsync("ollama", null))).Code);
    }

    [Fact]
    public void SettingsNormalizeSanitizesPerProviderModels()
    {
        var settings = new AppSettings
        {
            AiProvider = "openai",
            AiByokModel = "gpt-5.4-mini",
            AiModels = new Dictionary<string, string>
            {
                ["openai"] = "gpt-4o",
                ["groq"] = "llama-3.3-70b-versatile",
                ["gemini"] = "gemini-2.5-flash",
                ["unknown-provider"] = "model-x",
                ["mistral"] = "bad model with spaces",
                ["cloud"] = "gemini-3.5-flash-lite"
            }
        };
        AppSettings normalized = SettingsStore.Normalize(settings);
        Assert.Equal("openai", normalized.AiProvider);
        Assert.Equal("gpt-5.4-mini", normalized.AiByokModel);
        Assert.Equal("gpt-5.4-mini", normalized.AiModels["openai"]);
        Assert.Equal("llama-3.3-70b-versatile", normalized.AiModels["groq"]);
        Assert.Equal("gemini-2.5-flash", normalized.AiModels["gemini"]);
        Assert.Equal("gemini-3.5-flash-lite", normalized.AiModels["cloud"]);
        Assert.False(normalized.AiModels.ContainsKey("unknown-provider"));
        Assert.False(normalized.AiModels.ContainsKey("mistral"));

        // Migration: settings that only stored AiByokModel seed the current provider entry.
        var legacy = new AppSettings { AiProvider = "groq", AiByokModel = "llama-3.3-70b-versatile" };
        AppSettings migrated = SettingsStore.Normalize(legacy);
        Assert.Equal("llama-3.3-70b-versatile", migrated.AiModels["groq"]);

        // JSON clone (used by backup/sync payload snapshots) keeps the per-provider map.
        AppSettings clone = SettingsStore.Clone(migrated);
        Assert.Equal("llama-3.3-70b-versatile", clone.AiModels["groq"]);
    }

    [Fact]
    public void AiProvidersFirebaseDefaultsAndCatalog()
    {
        AiProviderPreset preset = AiProviders.Find("firebase")!;
        Assert.Equal(AiProtocol.FirebaseAi, preset.Protocol);
        Assert.False(preset.RequiresKey);
        Assert.True(preset.SupportsVision);
        Assert.Equal("https://firebasevertexai.googleapis.com/v1beta", preset.BaseUrl);
        Assert.Equal(preset, AiProviders.Resolve(" Firebase "));
        Assert.Equal("firebase", AiProviders.NormalizeId("", cloudAvailable: false, googleAiAvailable: true));
        Assert.Equal("gemini", AiProviders.NormalizeId("", cloudAvailable: false, googleAiAvailable: false));
        Assert.Equal("firebase", AiProviders.NormalizeId("cloud", cloudAvailable: false, googleAiAvailable: true));
        Assert.Equal("cloud", AiProviders.NormalizeId("cloud", cloudAvailable: true, googleAiAvailable: true));
        Assert.Equal("firebase", AiProviders.NormalizeId("nonsense", cloudAvailable: false, googleAiAvailable: true));
        Assert.Equal("gemini", AiProviders.NormalizeId("firebase", cloudAvailable: false, googleAiAvailable: false));
        Assert.Equal("openai", AiProviders.NormalizeId("openai", cloudAvailable: false, googleAiAvailable: true));
        Assert.True(FirebaseConfig.Create("demo-project", "AIzaFAKEKEY1234567890", "123-abc.apps.googleusercontent.com").GoogleAiAvailable);
        Assert.False(FirebaseConfig.Create("demo-project", "AIzaFAKEKEY1234567890").GoogleAiAvailable);
        Assert.False(FirebaseConfig.Create("", "").GoogleAiAvailable);
    }

    // ------------------------------------------------------------------ Sync end-to-end with in-memory Firestore

    private sealed class FakeFirestore
    {
        private readonly Dictionary<string, (Dictionary<string, object?> Fields, string UpdateTime)> _docs = new(StringComparer.Ordinal);
        private int _clock;

        public FakeHandler Handler { get; }

        /// <summary>When set, the next commit answers 500 and the flag resets (simulates a failed push).</summary>
        public bool FailNextCommit { get; set; }

        public FakeFirestore()
        {
            Handler = new FakeHandler { Responder = Respond };
        }

        public bool TryGet(string path, out Dictionary<string, object?> fields)
        {
            if (_docs.TryGetValue(path, out var doc)) { fields = doc.Fields; return true; }
            fields = new();
            return false;
        }

        /// <summary>Copies the stored documents so a test can simulate an out-of-band rollback.</summary>
        public Dictionary<string, (Dictionary<string, object?> Fields, string UpdateTime)> Capture() =>
            new(_docs, StringComparer.Ordinal);

        public void Restore(Dictionary<string, (Dictionary<string, object?> Fields, string UpdateTime)> snapshot)
        {
            _docs.Clear();
            foreach (var pair in snapshot) _docs[pair.Key] = pair.Value;
        }

        private HttpResponseMessage Respond(HttpRequestMessage request, string? body)
        {
            const string prefix = "https://firestore.googleapis.com/v1/projects/demo-project/databases/(default)/documents/";
            string url = request.RequestUri!.ToString();
            if (request.Method == HttpMethod.Get && url.StartsWith(prefix))
            {
                string path = Uri.UnescapeDataString(url[prefix.Length..]);
                if (!_docs.TryGetValue(path, out var doc)) return JsonResponse("{\"error\":{\"code\":404,\"message\":\"not found\"}}", 404);
                return JsonResponse(JsonSerializer.Serialize(new Dictionary<string, object?>
                {
                    ["name"] = "projects/demo-project/databases/(default)/documents/" + path,
                    ["updateTime"] = doc.UpdateTime,
                    ["fields"] = FirestoreValues.EncodeFields(doc.Fields)
                }));
            }
            if (request.Method == HttpMethod.Post && url.EndsWith(":commit"))
            {
                if (FailNextCommit)
                {
                    FailNextCommit = false;
                    return JsonResponse("{\"error\":{\"code\":500,\"message\":\"backend error\"}}", 500);
                }
                JsonElement writes = JsonDocument.Parse(body!).RootElement.GetProperty("writes");
                var copy = new Dictionary<string, (Dictionary<string, object?> Fields, string UpdateTime)>(_docs, StringComparer.Ordinal);
                var updateTimes = new List<string>();
                foreach (JsonElement write in writes.EnumerateArray())
                {
                    if (write.TryGetProperty("delete", out JsonElement delete))
                    {
                        copy.Remove(delete.GetString()!.Split("/documents/")[1]);
                        continue;
                    }
                    string path = write.GetProperty("update").GetProperty("name").GetString()!.Split("/documents/")[1];
                    if (write.TryGetProperty("currentDocument", out JsonElement precondition))
                    {
                        bool hasExists = precondition.TryGetProperty("exists", out JsonElement ex);
                        bool hasUpdateTime = precondition.TryGetProperty("updateTime", out JsonElement ut);
                        if (hasExists && hasUpdateTime) return InvalidArgument();
                        if (hasExists && ex.GetBoolean() != copy.ContainsKey(path)) return FailedPrecondition();
                        if (hasUpdateTime && (!copy.TryGetValue(path, out var current) || ut.GetString() != current.UpdateTime))
                            return FailedPrecondition();
                    }
                    Dictionary<string, object?> fields = FirestoreValues.DecodeFields(write.GetProperty("update").GetProperty("fields"));
                    string token = "2026-12-25T10:00:" + (++_clock).ToString("00") + "Z";
                    copy[path] = (fields, token);
                    updateTimes.Add(token);
                }
                foreach (var pair in copy) _docs[pair.Key] = pair.Value;
                foreach (string removed in _docs.Keys.Where(k => !copy.ContainsKey(k)).ToList()) _docs.Remove(removed);
                return JsonResponse(JsonSerializer.Serialize(new Dictionary<string, object?>
                {
                    ["commitTime"] = "2026-12-25T10:01:00Z",
                    ["writeResults"] = updateTimes.Select(t => new Dictionary<string, object?> { ["updateTime"] = t }).ToList()
                }));
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage FailedPrecondition() =>
            JsonResponse("{\"error\":{\"code\":400,\"status\":\"FAILED_PRECONDITION\",\"message\":\"changed\"}}", 400);

        private static HttpResponseMessage InvalidArgument() =>
            JsonResponse("{\"error\":{\"code\":400,\"status\":\"INVALID_ARGUMENT\",\"message\":\"invalid precondition\"}}", 400);
    }

    private sealed class Device
    {
        public SyncPayload Local { get; set; } = new();
        public List<SyncPayload> Applied { get; } = new();
        public SyncService Service { get; }
        public Device(FakeFirestore remote, string stateFile, SyncPayload local, string uid = "uid-1", int iterations = SyncCrypto.MinIterations)
        {
            Local = local;
            Service = new SyncService(Config(), new FirestoreRestClient(Config(), remote.Handler),
                (_, _) => Task.FromResult<FirebaseSession?>(new FirebaseSession(uid, "u@example.com", "id-token", "refresh", DateTimeOffset.UtcNow.AddHours(1))),
                () => Local,
                payload => { Applied.Add(payload); Local = payload; return true; },
                stateFile, "device-" + Path.GetFileNameWithoutExtension(stateFile), iterations);
        }
    }

    private static string TempState()
    {
        string dir = Path.Combine(Path.GetTempPath(), "typefixer-sync-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "sync-state.bin");
    }

    [Fact]
    public async Task SyncServicePushesPullsMergesAndKeepsCachedKey()
    {
        const string pass = "correct horse battery";
        var remote = new FakeFirestore();
        string fileA = TempState();
        string fileB = TempState();
        try
        {
            var a = new Device(remote, fileA, new SyncPayload { Settings = new SyncableSettings { Theme = "paper-ink", FontScale = 1.1 }, Snippets = new List<string> { "a" } });
            SyncOutcome first = await a.Service.SyncAsync(pass, SyncInitialPolicy.Merge);
            Assert.Equal(SyncOutcomeKind.Pushed, first.Kind);
            Assert.Equal(1, first.Revision);
            Assert.True((await a.Service.SyncAsync(null)).Kind == SyncOutcomeKind.UpToDate); // cached key works

            var b = new Device(remote, fileB, new SyncPayload { Snippets = new List<string> { "local-only" } });
            SyncRemoteInfo info = await b.Service.InspectAsync();
            Assert.True(info.Exists);
            Assert.Equal(1, info.Revision);
            Assert.False(info.HasCachedKey);

            SyncOutcome pulled = await b.Service.SyncAsync(pass, SyncInitialPolicy.ApplyRemote);
            Assert.Equal(SyncOutcomeKind.Pulled, pulled.Kind);
            Assert.Equal("paper-ink", b.Local.Settings.Theme);
            Assert.Equal(new[] { "a" }, b.Local.Snippets);

            b.Local.Snippets.Add("b");
            SyncOutcome pushedB = await b.Service.SyncAsync(null);
            Assert.Equal(SyncOutcomeKind.Pushed, pushedB.Kind);
            Assert.Equal(2, pushedB.Revision);

            SyncOutcome pulledA = await a.Service.SyncAsync(null);
            Assert.Equal(SyncOutcomeKind.Pulled, pulledA.Kind);
            Assert.Equal(new[] { "a", "b" }, a.Local.Snippets);
            Assert.Equal(SyncOutcomeKind.UpToDate, (await a.Service.SyncAsync(null)).Kind);

            // Both devices change: three-way merge keeps additions from both sides.
            a.Local.Snippets.Add("from-a");
            b.Local.Snippets.Add("from-b");
            Assert.Equal(SyncOutcomeKind.Pushed, (await b.Service.SyncAsync(null)).Kind); // rev 3
            SyncOutcome merged = await a.Service.SyncAsync(null);
            Assert.Equal(SyncOutcomeKind.Merged, merged.Kind);
            Assert.True(merged.AppliedRemote);
            Assert.True(merged.Pushed);
            Assert.Equal(4, merged.Revision);
            Assert.Equal(new[] { "a", "b", "from-a", "from-b" }, a.Local.Snippets);
            Assert.Equal(SyncOutcomeKind.Pulled, (await b.Service.SyncAsync(null)).Kind);
            Assert.Equal(new[] { "a", "b", "from-a", "from-b" }, b.Local.Snippets);

            // Wrong passphrase on a new device fails cleanly.
            string fileC = TempState();
            var c = new Device(remote, fileC, new SyncPayload());
            SyncException wrong = await Assert.ThrowsAsync<SyncException>(() => c.Service.SyncAsync("wrong passphrase", SyncInitialPolicy.ApplyRemote));
            Assert.Equal(SyncError.InvalidPassphrase, wrong.Code);

            // Change passphrase re-encrypts remotely; old cached key no longer decrypts, new passphrase does.
            SyncOutcome changed = await a.Service.ChangePassphraseAsync(pass, "new passphrase 123");
            Assert.Equal(5, changed.Revision);
            Assert.Equal(SyncOutcomeKind.UpToDate, (await a.Service.SyncAsync(null)).Kind);
            Assert.Equal(SyncError.PassphraseRequired, (await Assert.ThrowsAsync<SyncException>(() => b.Service.SyncAsync(null))).Code);
            SyncOutcome bReconnect = await b.Service.SyncAsync("new passphrase 123", SyncInitialPolicy.Merge);
            Assert.Equal(5, bReconnect.Revision);
            Assert.Equal("paper-ink", b.Local.Settings.Theme);
        }
        finally
        {
            foreach (string f in new[] { fileA, fileB })
            {
                try { Directory.Delete(Path.GetDirectoryName(f)!, true); } catch { }
            }
        }
    }

    [Fact]
    public async Task SyncServiceRefusesRolledBackCloudData()
    {
        const string pass = "correct horse battery";
        var remote = new FakeFirestore();
        string file = TempState();
        try
        {
            var a = new Device(remote, file, new SyncPayload { Snippets = new List<string> { "one" } });
            Assert.Equal(1, (await a.Service.SyncAsync(pass, SyncInitialPolicy.Merge)).Revision);
            var snapshotAtRev1 = remote.Capture();

            a.Local.Snippets.Add("two");
            SyncOutcome second = await a.Service.SyncAsync(null);
            Assert.Equal(SyncOutcomeKind.Pushed, second.Kind);
            Assert.Equal(2, second.Revision);

            // Someone restores an older cloud copy (revision 1) behind this device's back.
            remote.Restore(snapshotAtRev1);
            SyncException rollback = await Assert.ThrowsAsync<SyncException>(() => a.Service.SyncAsync(null));
            Assert.Equal(SyncError.RollbackDetected, rollback.Code);
            Assert.Equal(new[] { "one", "two" }, a.Local.Snippets); // local newer state is untouched

            // Replacing the cloud copy stays an explicit, allowed action.
            SyncOutcome replaced = await a.Service.SyncAsync(null, SyncInitialPolicy.ReplaceRemote);
            Assert.Equal(SyncOutcomeKind.Pushed, replaced.Kind);
            Assert.Equal(2, replaced.Revision);
            Assert.Equal(SyncOutcomeKind.UpToDate, (await a.Service.SyncAsync(null)).Kind);
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(file)!, true); } catch { }
        }
    }

    [Fact]
    public async Task SyncServiceMapsRepeated401ToAuthRequired()
    {
        var handler = new FakeHandler
        {
            Responder = (_, _) => JsonResponse("{\"error\":{\"code\":401,\"status\":\"UNAUTHENTICATED\",\"message\":\"expired\"}}", 401)
        };
        string file = TempState();
        try
        {
            var service = new SyncService(Config(), new FirestoreRestClient(Config(), handler),
                (_, _) => Task.FromResult<FirebaseSession?>(new FirebaseSession("uid-1", "u@example.com", "old", "refresh", DateTimeOffset.UtcNow.AddHours(1))),
                () => new SyncPayload(), _ => true, file, "device-test", SyncCrypto.MinIterations);
            SyncException ex = await Assert.ThrowsAsync<SyncException>(() => service.SyncAsync("correct horse battery"));
            Assert.Equal(SyncError.AuthRequired, ex.Code);
            // First attempt + one forced-refresh retry.
            Assert.Equal(2, handler.Requests.Count);
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(file)!, true); } catch { }
        }
    }

    [Fact]
    public async Task SyncServiceReplaceRemoteOverwritesUnreadableCloud()
    {
        const string oldPass = "correct horse battery";
        const string newPass = "brand new passphrase";
        var remote = new FakeFirestore();
        string fileA = TempState();
        string fileC = TempState();
        string fileD = TempState();
        try
        {
            var a = new Device(remote, fileA, new SyncPayload { Snippets = new List<string> { "a" } });
            Assert.Equal(1, (await a.Service.SyncAsync(oldPass)).Revision);

            var c = new Device(remote, fileC, new SyncPayload { Snippets = new List<string> { "c-fresh" }, Settings = new SyncableSettings { Theme = "paper-ink" } });
            Assert.Equal(SyncError.InvalidPassphrase, (await Assert.ThrowsAsync<SyncException>(() =>
                c.Service.SyncAsync("definitely wrong pass", SyncInitialPolicy.Merge))).Code);
            SyncOutcome replaced = await c.Service.SyncAsync(newPass, SyncInitialPolicy.ReplaceRemote);
            Assert.Equal(SyncOutcomeKind.Pushed, replaced.Kind);
            Assert.Equal(2, replaced.Revision);
            Assert.True(replaced.Pushed);
            Assert.False(replaced.AppliedRemote);

            var d = new Device(remote, fileD, new SyncPayload());
            SyncOutcome pulled = await d.Service.SyncAsync(newPass, SyncInitialPolicy.ApplyRemote);
            Assert.Equal(SyncOutcomeKind.Pulled, pulled.Kind);
            Assert.Equal(new[] { "c-fresh" }, d.Local.Snippets);
            Assert.Equal("paper-ink", d.Local.Settings.Theme);

            // The old device has a stale cached key for the old salt: it must be asked for the new passphrase.
            Assert.Equal(SyncError.PassphraseRequired, (await Assert.ThrowsAsync<SyncException>(() => a.Service.SyncAsync(null))).Code);
            SyncOutcome rejoined = await a.Service.SyncAsync(newPass, SyncInitialPolicy.Merge);
            Assert.Equal(SyncOutcomeKind.Pulled, rejoined.Kind);
            Assert.Equal(new[] { "c-fresh" }, a.Local.Snippets);
        }
        finally
        {
            foreach (string f in new[] { fileA, fileC, fileD })
            {
                try { Directory.Delete(Path.GetDirectoryName(f)!, true); } catch { }
            }
        }
    }

    [Fact]
    public async Task SyncServiceCachesKeyBeforePushAndReloadsStateFromDisk()
    {
        const string pass = "correct horse battery";
        var remote = new FakeFirestore();
        string fileB = TempState();
        string fileA = TempState();
        try
        {
            var a = new Device(remote, fileA, new SyncPayload { Snippets = new List<string> { "a" } });
            await a.Service.SyncAsync(pass);

            var b = new Device(remote, fileB, new SyncPayload { Snippets = new List<string> { "b-local" } });
            remote.FailNextCommit = true;
            SyncException failed = await Assert.ThrowsAsync<SyncException>(() => b.Service.SyncAsync(pass, SyncInitialPolicy.Merge));
            Assert.Equal(SyncError.ServerError, failed.Code);
            // The derived key was saved right after the decrypt, so the passphrase is not asked again.
            SyncRemoteInfo afterFail = await b.Service.InspectAsync();
            Assert.True(afterFail.HasCachedKey);
            Assert.False(afterFail.HasLocalBase);

            // A brand new service instance (app restart) reads the state from disk and syncs without a passphrase.
            var b2 = new Device(remote, fileB, b.Local);
            SyncOutcome retried = await b2.Service.SyncAsync(null, SyncInitialPolicy.Merge);
            Assert.Equal(SyncOutcomeKind.Merged, retried.Kind);
            Assert.Equal(2, retried.Revision);
            Assert.True(retried.Pushed);
            Assert.True(retried.StateSaved);
            Assert.Equal(2, b2.Local.Snippets.Count);
            Assert.Contains("a", b2.Local.Snippets);
            Assert.Contains("b-local", b2.Local.Snippets);

            var b3 = new Device(remote, fileB, b2.Local);
            Assert.Equal(SyncOutcomeKind.UpToDate, (await b3.Service.SyncAsync(null)).Kind);
        }
        finally
        {
            foreach (string f in new[] { fileA, fileB })
            {
                try { Directory.Delete(Path.GetDirectoryName(f)!, true); } catch { }
            }
        }
    }

    [Fact]
    public async Task SyncServiceReportsUnsavedState()
    {
        var remote = new FakeFirestore();
        string blocker = Path.Combine(Path.GetTempPath(), "typefixer-blocker-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(blocker, "x");
        string badPath = Path.Combine(blocker, "sub", "sync-state.bin");
        try
        {
            var service = new SyncService(Config(), new FirestoreRestClient(Config(), remote.Handler),
                (_, _) => Task.FromResult<FirebaseSession?>(new FirebaseSession("uid-1", "u@example.com", "id-token", "refresh", DateTimeOffset.UtcNow.AddHours(1))),
                () => new SyncPayload { Snippets = new List<string> { "x" } }, _ => true, badPath, "device-bad", SyncCrypto.MinIterations);
            SyncOutcome outcome = await service.SyncAsync("correct horse battery");
            Assert.Equal(SyncOutcomeKind.Pushed, outcome.Kind);
            Assert.False(outcome.StateSaved);
            Assert.False(service.LastStateSaved);
        }
        finally
        {
            try { File.Delete(blocker); } catch { }
        }
    }

    [Fact]
    public async Task SyncServiceMapsAuthNetworkErrorToNetwork()
    {
        var network = new SyncService(Config(), new FirestoreRestClient(Config(), new FakeHandler()),
            (_, _) => throw new FirebaseAuthException(FirebaseAuthError.Network, "offline"),
            () => new SyncPayload(), _ => true, TempState(), "device-net", SyncCrypto.MinIterations);
        Assert.Equal(SyncError.Network, (await Assert.ThrowsAsync<SyncException>(() => network.SyncAsync("correct horse battery"))).Code);

        var expired = new SyncService(Config(), new FirestoreRestClient(Config(), new FakeHandler()),
            (_, _) => throw new FirebaseAuthException(FirebaseAuthError.RefreshFailed, "revoked"),
            () => new SyncPayload(), _ => true, TempState(), "device-auth", SyncCrypto.MinIterations);
        Assert.Equal(SyncError.AuthRequired, (await Assert.ThrowsAsync<SyncException>(() => expired.SyncAsync("correct horse battery"))).Code);
    }

    [Fact]
    public async Task SyncServiceChunksLargePayloads()
    {
        const string pass = "correct horse battery";
        var remote = new FakeFirestore();
        string fileA = TempState();
        string fileB = TempState();
        try
        {
            var random = new Random(11);
            var snippets = new List<string>();
            for (int i = 0; i < 120; i++)
            {
                byte[] bytes = new byte[6000];
                random.NextBytes(bytes);
                snippets.Add(Convert.ToBase64String(bytes));
            }
            var a = new Device(remote, fileA, new SyncPayload { Snippets = snippets });
            SyncOutcome pushed = await a.Service.SyncAsync(pass);
            Assert.Equal(SyncOutcomeKind.Pushed, pushed.Kind);
            Assert.True(remote.TryGet("users/uid-1/sync/state", out Dictionary<string, object?> manifest));
            long chunkCount = FirestoreValues.Long(manifest, "chunkCount");
            Assert.True(chunkCount >= 2);
            Assert.Equal(string.Empty, FirestoreValues.String(manifest, "ciphertext"));
            Assert.True(remote.TryGet("users/uid-1/sync/r1-0", out _));

            var b = new Device(remote, fileB, new SyncPayload());
            SyncOutcome pulled = await b.Service.SyncAsync(pass, SyncInitialPolicy.ApplyRemote);
            Assert.Equal(SyncOutcomeKind.Pulled, pulled.Kind);
            Assert.Equal(snippets.Count, b.Local.Snippets.Count);
            Assert.Equal(snippets[17], b.Local.Snippets[17]);

            // Shrinking the payload again must switch back to an inline manifest and delete old chunks.
            a.Local.Snippets = new List<string> { "tiny" };
            SyncOutcome shrunk = await a.Service.SyncAsync(null);
            Assert.Equal(SyncOutcomeKind.Pushed, shrunk.Kind);
            Assert.True(remote.TryGet("users/uid-1/sync/state", out Dictionary<string, object?> newManifest));
            Assert.Equal(0L, FirestoreValues.Long(newManifest, "chunkCount"));
            Assert.False(string.IsNullOrEmpty(FirestoreValues.String(newManifest, "ciphertext")));
            Assert.False(remote.TryGet("users/uid-1/sync/r1-0", out _));
        }
        finally
        {
            foreach (string f in new[] { fileA, fileB })
            {
                try { Directory.Delete(Path.GetDirectoryName(f)!, true); } catch { }
            }
        }
    }

    [Fact]
    public async Task AiServiceOllamaDisablesReasoningAndRetriesWithoutIt()
    {
        var handler = new FakeHandler();
        var ai = new AiService(Config(), handler);
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize = (_, _) => Task.FromResult<FirebaseSession?>(null);
        var ollama = new AiProviderSettings("ollama", null, "qwen3.5:4b", ConsentGranted: true);
        int calls = 0;
        handler.Responder = (_, body) =>
        {
            calls++;
            Assert.Equal("http://localhost:11434/v1/chat/completions", handler.Requests.Last().Url);
            Assert.Null(handler.Requests.Last().Auth);
            if (calls == 1)
            {
                // An older Ollama that does not know reasoning_effort rejects the first attempt.
                Assert.Contains("\"reasoning_effort\":\"none\"", body);
                return JsonResponse("{\"error\":{\"message\":\"unknown field reasoning_effort\"}}", 400);
            }
            Assert.DoesNotContain("reasoning_effort", body);
            return JsonResponse("{\"model\":\"qwen3.5:4b\",\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"پاسخ محلی\"}}]}");
        };
        AiResponse retried = await ai.RunAsync(new AiRequest(AiTasks.Translate, "Hello", "fa"), ollama, authorize);
        Assert.Equal("پاسخ محلی", retried.Text);
        Assert.Equal(2, calls);

        // A normal Ollama call sends reasoning_effort:none so thinking models answer quickly.
        handler.Responder = (_, body) =>
        {
            Assert.Contains("\"reasoning_effort\":\"none\"", body);
            return JsonResponse("{\"model\":\"qwen3.5:4b\",\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"سریع\"}}]}");
        };
        Assert.Equal("سریع", (await ai.RunAsync(new AiRequest(AiTasks.Translate, "Hello", "fa"), ollama, authorize)).Text);

        // Other OpenAI-compatible providers never receive the Ollama-only field.
        var openAi = new AiProviderSettings("openai", "sk-user-key-123456", "gpt-5.4-mini", ConsentGranted: true);
        handler.Responder = (_, body) =>
        {
            Assert.DoesNotContain("reasoning_effort", body);
            return JsonResponse("{\"model\":\"gpt-5.4-mini\",\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"ok\"}}]}");
        };
        Assert.Equal("ok", (await ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"), openAi, authorize)).Text);

        // A cancellation that is not ours keeps surfacing as OperationCanceledException, while an
        // internal timeout (handler throws TaskCanceledException without caller cancellation) maps to Timeout.
        handler.Responder = (_, _) => throw new TaskCanceledException("simulated timeout");
        Assert.Equal(AiError.Timeout, (await Assert.ThrowsAsync<AiException>(() =>
            ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"), openAi, authorize))).Code);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        handler.Responder = (_, _) =>
        {
            cts.Token.ThrowIfCancellationRequested();
            return JsonResponse("{}");
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"), openAi, authorize, cts.Token));
    }

    [Fact]
    public async Task AiServiceSkipsGeminiThoughtParts()
    {
        var handler = new FakeHandler();
        var ai = new AiService(Config(), handler);
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize = (_, _) => Task.FromResult<FirebaseSession?>(null);
        var gemini = new AiProviderSettings("gemini", "AIzaFAKEKEY1234567890", "gemini-2.5-flash", ConsentGranted: true);
        handler.Responder = (request, _) =>
        {
            Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent", request.RequestUri!.ToString());
            return JsonResponse("{\"modelVersion\":\"gemini-2.5-flash\",\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"internal reasoning\",\"thought\":true},{\"text\":\"پاسخ نهایی\",\"thought\":false},{\"text\":\"\"}]}}]}");
        };
        AiResponse response = await ai.RunAsync(new AiRequest(AiTasks.Translate, "Hello", "fa"), gemini, authorize);
        Assert.Equal("پاسخ نهایی", response.Text);
        Assert.DoesNotContain("internal reasoning", response.Text);
    }

    [Fact]
    public void AiModelListPickDefaultSkipsNonChatModels()
    {
        // Saved model missing from the provider list: skip embedding/audio/image entries.
        Assert.Equal("qwen3.5:4b", AiModelList.PickDefault("llama3.1", new[] { "bge-m3:latest", "qwen3.5:4b" }));
        Assert.Equal("gpt-4o", AiModelList.PickDefault("old-model", new[] { "text-embedding-3-small", "gpt-5.4-mini", "gpt-4o" }));
        // Saved model present: keep it (null = no switch).
        Assert.Null(AiModelList.PickDefault("qwen3.5:4b", new[] { "bge-m3:latest", "qwen3.5:4b" }));
        // Only non-chat models: fall back to the first listed model.
        Assert.Equal("bge-m3:latest", AiModelList.PickDefault("llama3.1", new[] { "bge-m3:latest", "text-embedding-3-large" }));
        // Empty list: nothing to switch to.
        Assert.Null(AiModelList.PickDefault("llama3.1", Array.Empty<string>()));
        Assert.Null(AiModelList.PickDefault("llama3.1", null));
        // The provider's preferred default wins when it is in the list; TTS/voice/OCR/image/embed
        // entries are skipped as chat candidates.
        Assert.Equal("qwen/qwen3.8-27b", AiModelList.PickDefault("old-model", new[] { "allam-2-7b", "qwen/qwen3.8-27b" }, "qwen/qwen3.8-27b"));
        Assert.Equal("qwen3.5:4b", AiModelList.PickDefault("old-model", new[] { "mistral-ocr-latest", "grok-voice-3.0", "qwen3.5:4b" }));
        // PickAlternative never returns the failed id and prefers the preset default.
        Assert.Equal("qwen/qwen3.8-27b", AiModelList.PickAlternative("qwen/qwen3.8-27b", "llama-3.3-70b-versatile", new[] { "llama-3.3-70b-versatile", "qwen/qwen3.8-27b", "whisper-large-v3" }));
        Assert.Equal("openai/gpt-oss-120b", AiModelList.PickAlternative("qwen/qwen3.8-27b", "qwen/qwen3.8-27b", new[] { "qwen/qwen3.8-27b", "openai/gpt-oss-120b", "whisper-large-v3" }));
        Assert.Null(AiModelList.PickAlternative("x", "only-model", new[] { "only-model" }));
        Assert.Equal("qwen/qwen3.8-27b", AiProviders.Find("groq")!.DefaultModel);
        Assert.Equal("https://api.grok.com/v1", AiProviders.Find("xai")!.BaseUrl);
        Assert.Equal("https://api.groq.com/openai/v1", AiProviders.Find("groq")!.BaseUrl);
        Assert.Null(AiProviders.Find("mistral"));
        Assert.Null(AiProviders.Find("opencode-go"));
        Assert.DoesNotContain(AiProviders.All, p => p.Id == "mistral");
        Assert.DoesNotContain(AiProviders.All, p => p.Id == "opencode-go");
    }

    [Fact]
    public void AiErrorDetailShortensProviderMessagesForDisplay()
    {
        Assert.Equal("The model has been decommissioned", AiErrorDetail.Shorten("  The model\n  has been\tdecommissioned  "));
        Assert.Equal(string.Empty, AiErrorDetail.Shorten(null));
        Assert.Equal(string.Empty, AiErrorDetail.Shorten("   "));
        string shortened = AiErrorDetail.Shorten(new string('x', 400));
        Assert.True(shortened.Length <= AiErrorDetail.MaxDisplayChars);
        Assert.EndsWith("…", shortened);
    }

    [Fact]
    public async Task AiServiceParsesProviderErrorShapesAndPreservesDetail()
    {
        var handler = new FakeHandler();
        var ai = new AiService(Config(), handler);
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize = (_, _) => Task.FromResult<FirebaseSession?>(null);
        var openAiShape = new AiProviderSettings("openai", "sk-openai-key-123456", "gpt-5.4-mini", ConsentGranted: true);
        var groq = new AiProviderSettings("groq", "gsk-groq-key-123456", "qwen/qwen3.8-27b", ConsentGranted: true);
        var request = new AiRequest(AiTasks.Summarize, "text");
        byte[] png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2 };
        async Task<AiException> ErrorFor(AiProviderSettings settings, string json, int status, bool image = false)
        {
            handler.Responder = (_, _) => JsonResponse(json, status);
            return await Assert.ThrowsAsync<AiException>(() => image
                ? ai.RunImageAsync(new AiVisionRequest(png, "fa"), settings, authorize)
                : ai.RunAsync(request, settings, authorize));
        }

        // Top-level message shape (Mistral-style): a 400 is ProviderRejected carrying the real provider text.
        AiException topLevelRejected = await ErrorFor(openAiShape, "{\"object\":\"error\",\"message\":\"Invalid value for messages[1]\",\"type\":\"invalid_request_error\"}", 400);
        Assert.Equal(AiError.ProviderRejected, topLevelRejected.Code);
        Assert.Equal("Invalid value for messages[1]", topLevelRejected.ProviderMessage);
        // 422 FastAPI detail list.
        AiException detailList = await ErrorFor(openAiShape, "{\"detail\":[{\"loc\":[\"body\",\"messages\",0,\"content\"],\"msg\":\"Field required\",\"type\":\"missing\"}]}", 422);
        Assert.Equal(AiError.ProviderRejected, detailList.Code);
        Assert.Contains("body.messages.0.content: Field required", detailList.ProviderMessage);
        // A plain-text/HTML gateway body is kept as a short detail too.
        AiException plain = await ErrorFor(openAiShape, "<html><body>upstream rejected</body></html>", 400);
        Assert.Equal(AiError.ProviderRejected, plain.Code);
        Assert.Contains("upstream rejected", plain.ProviderMessage);

        // Groq/OpenAI nested error shape: decommissioned model is ModelNotFound, not InvalidInput.
        AiException groqModel = await ErrorFor(groq, "{\"error\":{\"message\":\"The model `llama-3.3-70b-versatile` has been decommissioned and is no longer supported.\",\"type\":\"invalid_request_error\",\"code\":\"model_decommissioned\"}}", 400);
        Assert.Equal(AiError.ModelNotFound, groqModel.Code);
        // Groq TPM "Request too large" is a quota error.
        AiException groqTpm = await ErrorFor(groq, "{\"error\":{\"message\":\"Request too large for model `qwen/qwen3.8-27b` in organization org_1 on tokens per minute (TPM): Limit 12000, Used 3000, Requested 9500.\",\"type\":\"tokens\"}}", 400);
        Assert.Equal(AiError.QuotaExceeded, groqTpm.Code);
        // Context limit maps to InputTooLong (auto-split then decides whether smaller chunks fit).
        AiException groqLong = await ErrorFor(groq, "{\"error\":{\"message\":\"Please reduce the length of the messages\",\"type\":\"invalid_request_error\"}}", 400);
        Assert.Equal(AiError.InputTooLong, groqLong.Code);
        // A text-only model rejecting an image request, even when the wording does not mention "support".
        AiException groqVision = await ErrorFor(groq, "{\"error\":{\"message\":\"messages[1].content: Expected a value of type 'string'\",\"type\":\"invalid_request_error\"}}", 400, image: true);
        Assert.Equal(AiError.VisionUnsupported, groqVision.Code);
    }

    [Fact]
    public async Task AiServiceSwitchesModelOnceWhenProviderReportsItUnavailable()
    {
        var handler = new FakeHandler();
        var ai = new AiService(Config(), handler);
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize = (_, _) => Task.FromResult<FirebaseSession?>(null);
        // Saved legacy Groq model; Groq says it is decommissioned and /models lists the current models.
        var groq = new AiProviderSettings("groq", "gsk-groq-key-123456", "llama-3.3-70b-versatile", ConsentGranted: true);
        handler.Responder = (request, body) =>
        {
            string url = request.RequestUri!.ToString();
            if (url.EndsWith("/models", StringComparison.Ordinal))
                return JsonResponse("{\"data\":[{\"id\":\"bge-embed\"},{\"id\":\"openai/gpt-oss-120b\"},{\"id\":\"qwen/qwen3.8-27b\"},{\"id\":\"whisper-large-v3\"}]}");
            Assert.Equal("https://api.groq.com/openai/v1/chat/completions", url);
            if (body!.Contains("llama-3.3-70b-versatile"))
                return JsonResponse("{\"error\":{\"message\":\"The model `llama-3.3-70b-versatile` has been decommissioned.\",\"type\":\"invalid_request_error\"}}", 400);
            Assert.Contains("\"model\":\"qwen/qwen3.8-27b\"", body);
            return JsonResponse("{\"model\":\"qwen/qwen3.8-27b\",\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"Recovered\"}}]}");
        };
        AiResponse response = await ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"), groq, authorize);
        Assert.Equal("Recovered", response.Text);
        Assert.True(response.ModelSwitched);
        Assert.Equal("qwen/qwen3.8-27b", response.Model);
        Assert.Equal(2, handler.Requests.Count(r => r.Method == "POST"));
        Assert.Contains(handler.Requests, r => r.Method == "GET" && r.Url.EndsWith("/models"));
        // Once switched, the next call with the new model uses it directly (no extra /models probe).
        int before = handler.Requests.Count;
        AiResponse again = await ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"), groq with { Model = response.Model }, authorize);
        Assert.False(again.ModelSwitched);
        Assert.Equal(before + 1, handler.Requests.Count);

        // The same recovery works for OCR image requests: the preferred default (qwen vision model) is picked.
        byte[] png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };
        handler.Responder = (request, body) =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/models", StringComparison.Ordinal))
                return JsonResponse("{\"data\":[{\"id\":\"llama-3.3-70b-versatile\"},{\"id\":\"qwen/qwen3.8-27b\"}]}");
            if (body!.Contains("llama-3.3-70b-versatile"))
                return JsonResponse("{\"error\":{\"message\":\"The model `llama-3.3-70b-versatile` is no longer available.\"}}", 400);
            Assert.Contains("\"model\":\"qwen/qwen3.8-27b\"", body);
            return JsonResponse("{\"model\":\"qwen/qwen3.8-27b\",\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"متن تصویر\"}}]}");
        };
        AiResponse vision = await ai.RunImageAsync(new AiVisionRequest(png, "fa"), groq, authorize);
        Assert.Equal("متن تصویر", vision.Text);
        Assert.True(vision.ModelSwitched);
        Assert.Equal("qwen/qwen3.8-27b", vision.Model);
    }

    [Fact]
    public async Task AiServiceRetriesImageUrlAsStringForMistralStyleProvider()
    {
        var handler = new FakeHandler();
        var ai = new AiService(Config(), handler);
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize = (_, _) => Task.FromResult<FirebaseSession?>(null);
        byte[] png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };
        var custom = new AiCustomProvider
        {
            Id = "custom-0123456789ab",
            Name = "Mistral style",
            BaseUrl = "https://custom.example/v1",
            Model = "vision-model"
        };
        AiProviders.SetCustomProviders(AiCustomProviders.ToPresets(new[] { custom }));
        try
        {
            var settings = new AiProviderSettings(custom.Id, "sk-custom-key-123456", custom.Model, ConsentGranted: true);
            int calls = 0;
            handler.Responder = (request, body) =>
            {
                calls++;
                Assert.Equal("https://custom.example/v1/chat/completions", request.RequestUri!.ToString());
                if (calls == 1)
                {
                    Assert.Contains("\"image_url\":{\"url\":\"data:image/png;base64,", body);
                    return JsonResponse("{\"error\":{\"message\":\"messages[1].content.1.image_url: must be a string\"}}", 400);
                }
                Assert.Contains("\"image_url\":\"data:image/png;base64,", body);
                Assert.DoesNotContain("\"image_url\":{\"url\"", body);
                return JsonResponse("{\"model\":\"vision-model\",\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"Custom OCR\"}}]}");
            };
            AiResponse response = await ai.RunImageAsync(new AiVisionRequest(png, "fa+en"), settings, authorize);
            Assert.Equal("Custom OCR", response.Text);
            Assert.Equal(custom.Id, response.Provider);
            Assert.Equal(2, calls);
        }
        finally
        {
            AiProviders.SetCustomProviders(Array.Empty<AiProviderPreset>());
        }
    }

    [Fact]
    public void AiTextChunkerSplitsAtBoundariesAndNeverSplitsSurrogates()
    {
        string text = string.Join("\n\n", Enumerable.Range(0, 8).Select(i => "Paragraph " + i + " " + new string('a', 120)));
        List<string> chunks = AiTextChunker.Split(text, 300);
        Assert.True(chunks.Count >= 3);
        Assert.All(chunks, c => Assert.InRange(c.Length, 1, 300));
        Assert.Equal(string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)),
            string.Join(" ", string.Join(" ", chunks).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        Assert.Empty(AiTextChunker.Split("   \n  ", 100));
        Assert.Empty(AiTextChunker.Split(null, 100));

        // Sentence boundary in Persian.
        string persian = string.Concat(Enumerable.Repeat("این یک جملهٔ آزمایشی است. ", 12));
        List<string> persianChunks = AiTextChunker.Split(persian, 60);
        Assert.True(persianChunks.Count > 1);
        Assert.All(persianChunks, c => Assert.InRange(c.Length, 1, 60));
        Assert.All(persianChunks.Take(persianChunks.Count - 1), c => Assert.EndsWith(".", c));
        Assert.Equal(persian.Trim().Replace(" ", string.Empty), string.Concat(persianChunks).Replace(" ", string.Empty));

        // Hard cut never splits a UTF-16 surrogate pair.
        string emoji = new string('x', 9) + char.ConvertFromUtf32(0x1F600) + new string('y', 10);
        List<string> pieces = AiTextChunker.Split(emoji, 10);
        Assert.Equal(emoji, string.Concat(pieces));
        Assert.All(pieces, p => Assert.InRange(p.Length, 1, 10));
        Assert.All(pieces, p => Assert.False(char.IsHighSurrogate(p[^1])));

        // SplitInHalf returns two parts that cover the same words.
        List<string> halves = AiTextChunker.SplitInHalf("one two three four five six seven eight nine ten");
        Assert.Equal(2, halves.Count);
        Assert.Equal("one two three four five six seven eight nine ten", string.Join(" ", halves));
    }

    [Fact]
    public async Task AiServiceChunksLongTextAndReportsProgress()
    {
        var handler = new FakeHandler();
        var ai = new AiService(Config(), handler);
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize = (_, _) => Task.FromResult<FirebaseSession?>(null);
        var openAi = new AiProviderSettings("openai", "sk-user-key-123456", "gpt-5.4-mini", ConsentGranted: true);
        var progress = new List<(int Part, int Total)>();
        handler.Responder = (request, body) =>
        {
            Assert.Equal("https://api.openai.com/v1/chat/completions", request.RequestUri!.ToString());
            using JsonDocument doc = JsonDocument.Parse(body!);
            string userText = doc.RootElement.GetProperty("messages")[1].GetProperty("content").GetString() ?? string.Empty;
            Assert.InRange(userText.Length, 1, AiPromptBuilder.MaxInputChars);
            return JsonResponse("{\"model\":\"gpt-5.4-mini\",\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"part\"}}]}");
        };
        string longText = string.Join("\n\n", Enumerable.Range(0, 4).Select(i => "Section " + i + ": " + new string('b', 4500)));
        int expectedChunks = AiTextChunker.Split(longText, AiPromptBuilder.MaxInputChars).Count;
        Assert.True(expectedChunks > 1);
        AiResponse response = await ai.RunAsync(new AiRequest(AiTasks.Translate, longText, "en"), openAi, authorize, default,
            (part, total) => progress.Add((part, total)));
        Assert.Equal(expectedChunks, handler.Requests.Count);
        Assert.Equal(string.Join("\n\n", Enumerable.Repeat("part", expectedChunks)), response.Text);
        Assert.Equal(expectedChunks, progress.Count);
        Assert.Equal((1, expectedChunks), progress[0]);
        Assert.Equal((expectedChunks, expectedChunks), progress[^1]);
        // Each chunk keeps the task's system prompt and target language is validated once.
        Assert.All(handler.Requests, r => Assert.Contains("\"role\":\"system\"", r.Body));
    }

    [Fact]
    public async Task AiServiceSummarizesLongTextWithMapReduce()
    {
        var handler = new FakeHandler();
        var ai = new AiService(Config(), handler);
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize = (_, _) => Task.FromResult<FirebaseSession?>(null);
        var openAi = new AiProviderSettings("openai", "sk-user-key-123456", "gpt-5.4-mini", ConsentGranted: true);
        int calls = 0;
        string? lastBody = null;
        handler.Responder = (request, body) =>
        {
            calls++;
            lastBody = body;
            if (calls <= 2)
                return JsonResponse("{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"PART" + calls + "\"}}]}");
            return JsonResponse("{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"FINAL\"}}]}");
        };
        string longText = new string('س', 7000) + "\n\n" + new string('م', 7000);
        AiResponse response = await ai.RunAsync(new AiRequest(AiTasks.Summarize, longText), openAi, authorize);
        Assert.Equal("FINAL", response.Text);
        Assert.Equal(3, calls);
        Assert.Contains("PART1", lastBody);
        Assert.Contains("PART2", lastBody);
    }

    [Fact]
    public async Task AiServiceSplitsChunkInHalfWhenProviderRejectsLength()
    {
        var handler = new FakeHandler();
        var ai = new AiService(Config(), handler);
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize = (_, _) => Task.FromResult<FirebaseSession?>(null);
        var openAi = new AiProviderSettings("openai", "sk-user-key-123456", "gpt-5.4-mini", ConsentGranted: true);
        int calls = 0;
        handler.Responder = (request, body) =>
        {
            calls++;
            using JsonDocument doc = JsonDocument.Parse(body!);
            string userText = doc.RootElement.GetProperty("messages")[1].GetProperty("content").GetString() ?? string.Empty;
            if (userText.Length > 1500)
                return JsonResponse("{\"error\":{\"message\":\"This model's maximum context length is exceeded\",\"type\":\"invalid_request_error\"}}", 400);
            return JsonResponse("{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"ok\"}}]}");
        };
        string text = new string('a', 3000);
        AiResponse response = await ai.RunAsync(new AiRequest(AiTasks.Summarize, text), openAi, authorize);
        // First request (3000 chars) is rejected, each 1500-char half succeeds, and the summarize
        // task then folds the two partial summaries into one consolidated summary.
        Assert.Equal(4, calls);
        Assert.Equal("ok", response.Text);
    }

    [Fact]
    public async Task AiServiceSummarizeFailsLoudlyWhenReductionCannotFit()
    {
        var handler = new FakeHandler();
        var ai = new AiService(Config(), handler);
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize = (_, _) => Task.FromResult<FirebaseSession?>(null);
        var openAi = new AiProviderSettings("openai", "sk-user-key-123456", "gpt-5.4-mini", ConsentGranted: true);
        handler.Responder = (request, body) =>
        {
            using JsonDocument doc = JsonDocument.Parse(body!);
            string userText = doc.RootElement.GetProperty("messages")[1].GetProperty("content").GetString() ?? string.Empty;
            // A model that echoes the full input as its "summary" never shrinks the text.
            string json = JsonSerializer.Serialize(new
            {
                choices = new[] { new { message = new { role = "assistant", content = userText } } }
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        };
        string longText = new string('س', 7000) + "\n\n" + new string('م', 2000);
        AiException ex = await Assert.ThrowsAsync<AiException>(() =>
            ai.RunAsync(new AiRequest(AiTasks.Summarize, longText), openAi, authorize));
        Assert.Equal(AiError.InputTooLong, ex.Code);
        Assert.True(handler.Requests.Count > 2);
    }

    [Fact]
    public void AiCustomProvidersValidateAndNormalize()
    {
        Assert.True(AiCustomProviders.TryNormalizeBaseUrl(" https://api.example.com/v1/ ", out string clean));
        Assert.Equal("https://api.example.com/v1", clean);
        Assert.True(AiCustomProviders.TryNormalizeBaseUrl("https://api.example.com/v1/chat/completions", out clean));
        Assert.Equal("https://api.example.com/v1", clean);
        Assert.True(AiCustomProviders.TryNormalizeBaseUrl("http://localhost:11434/v1", out clean));
        Assert.Equal("http://localhost:11434/v1", clean);
        Assert.False(AiCustomProviders.TryNormalizeBaseUrl("http://api.example.com/v1", out _));
        Assert.False(AiCustomProviders.TryNormalizeBaseUrl("ftp://api.example.com/v1", out _));
        Assert.False(AiCustomProviders.TryNormalizeBaseUrl("https://api.example.com/v1?x=1", out _));
        Assert.False(AiCustomProviders.TryNormalizeBaseUrl("https://user:pass@api.example.com/v1", out _));

        string id = AiCustomProviders.NewId(Array.Empty<string>());
        Assert.True(AiCustomProviders.IsValidId(id));
        var items = new[]
        {
            new AiCustomProvider { Id = id, Name = "  My   Provider ", BaseUrl = "https://api.example.com/v1/", Model = "gpt-4o-mini" },
            new AiCustomProvider { Id = "custom-aaaaaaaaaaaa", Name = "my provider", BaseUrl = "https://api.example.com/v1", Model = "gpt-4o-mini" },
            new AiCustomProvider { Id = "bad-id", Name = "Bad", BaseUrl = "https://api.example.com/v1", Model = "gpt-4o-mini" },
            new AiCustomProvider { Id = "custom-bbbbbbbbbbbb", Name = "Bad URL", BaseUrl = "http://api.example.com/v1", Model = "gpt-4o-mini" },
            new AiCustomProvider { Id = "custom-cccccccccccc", Name = "No Model", BaseUrl = "https://api.example.com/v1", Model = "bad model" }
        };
        List<AiCustomProvider> normalized = AiCustomProviders.Normalize(items);
        Assert.Single(normalized);
        Assert.Equal(id, normalized[0].Id);
        Assert.Equal("My Provider", normalized[0].Name);
        Assert.Equal("https://api.example.com/v1", normalized[0].BaseUrl);

        AiProviderPreset preset = AiCustomProviders.ToPresets(normalized)[0];
        Assert.True(preset.IsCustom);
        Assert.Equal("My Provider", preset.DisplayName);
        Assert.Equal(AiProtocol.OpenAiCompatible, preset.Protocol);
        Assert.False(preset.RequiresKey);
        Assert.Equal("https://api.example.com/v1", preset.BaseUrl);
    }

    [Fact]
    public void AiProvidersResolveCustomAndHiddenProviders()
    {
        var custom = new AiCustomProvider
        {
            Id = "custom-0123456789ab",
            Name = "Local Gateway",
            BaseUrl = "http://127.0.0.1:8080/v1",
            Model = "local-model"
        };
        List<AiProviderPreset> presets = AiCustomProviders.ToPresets(new[] { custom });
        AiProviders.SetCustomProviders(presets);
        try
        {
            AiProviderPreset? found = AiProviders.Find(custom.Id);
            Assert.NotNull(found);
            Assert.Equal("Local Gateway", found!.DisplayName);
            Assert.Equal(custom.Id, AiProviders.Resolve(custom.Id).Id);
            Assert.Equal(custom.Id, AiProviders.NormalizeId(custom.Id, cloudAvailable: false, googleAiAvailable: true));
            Assert.Equal("gemini", AiProviders.NormalizeId("groq", cloudAvailable: false, hidden: new[] { "groq" }));
            Assert.Equal("openai", AiProviders.NormalizeId("", cloudAvailable: false, hidden: new[] { "gemini" }));
            Assert.Equal("cloud", AiProviders.NormalizeId("", cloudAvailable: true, hidden: new[] { "gemini", "openai", "groq", "deepseek", "openrouter", "xai", "ollama" }));
        }
        finally
        {
            AiProviders.SetCustomProviders(Array.Empty<AiProviderPreset>());
        }
    }

    [Fact]
    public void SettingsNormalizeKeepsCustomProvidersAndHiddenDefaults()
    {
        var custom = new AiCustomProvider
        {
            Id = "custom-0123456789ab",
            Name = "Local Gateway",
            BaseUrl = "http://127.0.0.1:8080/v1",
            Model = "local-model"
        };
        var settings = new AppSettings
        {
            AiProvider = custom.Id,
            AiByokModel = "local-model",
            AiModels = new Dictionary<string, string>
            {
                [custom.Id] = "local-model",
                ["groq"] = "qwen/qwen3.8-27b",
                ["google-gemini"] = "gemini-3.5-flash-lite"
            },
            AiCustomProviders = new List<AiCustomProvider> { custom },
            AiHiddenProviders = new List<string> { "groq", "not-a-provider", "firebase" }
        };
        AppSettings normalized = SettingsStore.Normalize(settings);
        Assert.Equal(custom.Id, normalized.AiProvider);
        Assert.Equal("local-model", normalized.AiByokModel);
        Assert.Equal("local-model", normalized.AiModels[custom.Id]);
        Assert.False(normalized.AiModels.ContainsKey("groq"));
        Assert.Single(normalized.AiCustomProviders);
        Assert.Equal(new[] { "groq" }, normalized.AiHiddenProviders);

        AppSettings hiddenCurrent = SettingsStore.Normalize(new AppSettings
        {
            AiProvider = "groq",
            AiByokModel = "qwen/qwen3.8-27b",
            AiHiddenProviders = new List<string> { "groq" }
        });
        Assert.Equal("gemini", hiddenCurrent.AiProvider);
        Assert.Equal("gemini-3.5-flash-lite", hiddenCurrent.AiByokModel);
    }

    [Fact]
    public void ByokKeyStoreUsesCustomIdsWithoutTouchingGemini()
    {
        string dir = Path.Combine(Path.GetTempPath(), "typefixer-key-custom-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string? previous = AppPaths.DataOverride;
        try
        {
            AppPaths.DataOverride = dir;
            Assert.True(ByokKeyStore.Save("gemini", "AIzaGeminiKey1234567890"));
            Assert.True(ByokKeyStore.Save("custom-0123456789ab", "sk-custom-key-123456"));
            ByokKeyStore.Delete("mistral");
            Assert.Equal("AIzaGeminiKey1234567890", ByokKeyStore.Load("gemini"));
            Assert.Equal("sk-custom-key-123456", ByokKeyStore.Load("custom-0123456789ab"));
            Assert.Null(ByokKeyStore.Load("mistral"));
            ByokKeyStore.Delete("custom-0123456789ab");
            Assert.Null(ByokKeyStore.Load("custom-0123456789ab"));
            Assert.Equal("AIzaGeminiKey1234567890", ByokKeyStore.Load("gemini"));
        }
        finally
        {
            AppPaths.DataOverride = previous;
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public async Task AiServiceCustomProviderCanRunWithoutKeyAndListModels()
    {
        var handler = new FakeHandler();
        var ai = new AiService(Config(), handler);
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize = (_, _) => Task.FromResult<FirebaseSession?>(null);
        var custom = new AiCustomProvider
        {
            Id = "custom-0123456789ab",
            Name = "Local Gateway",
            BaseUrl = "http://127.0.0.1:8080/v1",
            Model = "local-model"
        };
        AiProviders.SetCustomProviders(AiCustomProviders.ToPresets(new[] { custom }));
        try
        {
            var settings = new AiProviderSettings(custom.Id, null, custom.Model, ConsentGranted: true);
            handler.Responder = (request, _) =>
            {
                if (request.Method == HttpMethod.Get)
                {
                    Assert.Equal("http://127.0.0.1:8080/v1/models", request.RequestUri!.ToString());
                    return JsonResponse("{\"data\":[{\"id\":\"local-model\"}]}");
                }
                Assert.Equal("http://127.0.0.1:8080/v1/chat/completions", request.RequestUri!.ToString());
                Assert.Null(handler.Requests.Last().Auth);
                return JsonResponse("{\"model\":\"local-model\",\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"Local answer\"}}]}");
            };
            AiResponse response = await ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"), settings, authorize);
            Assert.Equal("Local answer", response.Text);
            Assert.Equal(custom.Id, response.Provider);
            Assert.Equal(new[] { "local-model" }, await ai.ListModelsAsync(custom.Id, null));

            handler.Responder = (request, _) =>
            {
                Assert.Equal("http://127.0.0.1:8080/v1/chat/completions", request.RequestUri!.ToString());
                Assert.Equal("Bearer sk-custom-key-123456", handler.Requests.Last().Auth);
                return JsonResponse("{\"model\":\"local-model\",\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"Keyed answer\"}}]}");
            };
            AiResponse keyed = await ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"),
                settings with { ByokKey = "sk-custom-key-123456" }, authorize);
            Assert.Equal("Keyed answer", keyed.Text);
        }
        finally
        {
            AiProviders.SetCustomProviders(Array.Empty<AiProviderPreset>());
        }
    }

    [Fact]
    public async Task AiServiceRetriesSystemRoleAndMapsEntitlementAndMissingModelErrors()
    {
        var handler = new FakeHandler();
        var ai = new AiService(Config(), handler);
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize = (_, _) => Task.FromResult<FirebaseSession?>(null);
        var openAi = new AiProviderSettings("openai", "sk-user-key-123456", "gpt-5.4-mini", ConsentGranted: true);
        int calls = 0;
        handler.Responder = (_, body) =>
        {
            calls++;
            if (calls == 1)
            {
                Assert.Contains("\"role\":\"system\"", body);
                return JsonResponse("{\"error\":{\"message\":\"System role not supported by this model\"}}", 400);
            }
            Assert.DoesNotContain("\"role\":\"system\"", body);
            Assert.Contains("\"role\":\"user\"", body);
            Assert.Contains("Summarize the user", body);
            return JsonResponse("{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"Merged\"}}]}");
        };
        AiResponse response = await ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"), openAi, authorize);
        Assert.Equal("Merged", response.Text);
        Assert.Equal(2, calls);

        async Task<AiException> ErrorFor(int status, string json)
        {
            handler.Responder = (_, _) => JsonResponse(json, status);
            return await Assert.ThrowsAsync<AiException>(() => ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"), openAi, authorize));
        }
        AiException credits = await ErrorFor(402, "{\"error\":{\"message\":\"Insufficient credits\"}}");
        Assert.Equal(AiError.QuotaExceeded, credits.Code);
        Assert.Contains("Insufficient credits", credits.ProviderMessage);
        AiException entitlement = await ErrorFor(403, "{\"error\":{\"message\":\"EntitlementError: no active subscription\",\"code\":\"EntitlementError\"}}");
        Assert.Equal(AiError.QuotaExceeded, entitlement.Code);
        Assert.Contains("EntitlementError", entitlement.ProviderMessage);
        AiException missing = await ErrorFor(400, "{\"error\":{\"message\":\"Model Not Exist: foo\"}}");
        Assert.Equal(AiError.ModelNotFound, missing.Code);
        AiException missing2 = await ErrorFor(400, "{\"error\":{\"code\":\"model_not_found\",\"message\":\"The requested model is unavailable\"}}");
        Assert.Equal(AiError.ModelNotFound, missing2.Code);
        // Persistent system-role rejection must stay a provider rejection, never a model fallback.
        handler.Responder = (_, _) => JsonResponse("{\"error\":{\"message\":\"System role not supported by this model\"}}", 400);
        AiException system = await Assert.ThrowsAsync<AiException>(() =>
            ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"), openAi, authorize));
        Assert.Equal(AiError.ProviderRejected, system.Code);
    }

    [Fact]
    public async Task AiServiceRefusesUnknownProviderInsteadOfFallingBackToGemini()
    {
        var handler = new FakeHandler();
        var ai = new AiService(Config(), handler);
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize = (_, _) => Task.FromResult<FirebaseSession?>(null);
        var removed = new AiProviderSettings("custom-0123456789ab", "sk-custom-key-123456", "local-model", ConsentGranted: true);
        byte[] png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };
        Assert.Equal(AiError.ProviderRemoved, (await Assert.ThrowsAsync<AiException>(() =>
            ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"), removed, authorize))).Code);
        Assert.Equal(AiError.ProviderRemoved, (await Assert.ThrowsAsync<AiException>(() =>
            ai.RunImageAsync(new AiVisionRequest(png), removed, authorize))).Code);
        Assert.Equal(AiError.ProviderRemoved, (await Assert.ThrowsAsync<AiException>(() =>
            ai.ListModelsAsync(removed.Provider, removed.ByokKey))).Code);
        Assert.Empty(handler.Requests);

        // Removing the provider between chunks must not send the next chunk/key to Gemini either.
        var custom = new AiCustomProvider
        {
            Id = "custom-0123456789ab",
            Name = "Local Gateway",
            BaseUrl = "http://127.0.0.1:8080/v1",
            Model = "local-model"
        };
        AiProviders.SetCustomProviders(AiCustomProviders.ToPresets(new[] { custom }));
        try
        {
            var live = new AiProviderSettings(custom.Id, "sk-custom-key-123456", custom.Model, ConsentGranted: true);
            handler.Responder = (_, _) =>
            {
                AiProviders.SetCustomProviders(Array.Empty<AiProviderPreset>());
                return JsonResponse("{\"model\":\"local-model\",\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"part\"}}]}");
            };
            string longText = string.Join("\n\n", Enumerable.Range(0, 2).Select(i => "Section " + i + ": " + new string('a', 4500)));
            Assert.Equal(AiError.ProviderRemoved, (await Assert.ThrowsAsync<AiException>(() =>
                ai.RunAsync(new AiRequest(AiTasks.Translate, longText, "en"), live, authorize))).Code);
            Assert.Single(handler.Requests);
        }
        finally
        {
            AiProviders.SetCustomProviders(Array.Empty<AiProviderPreset>());
        }
    }

    [Fact]
    public void AiCustomProviderLoopbackValidationMatchesProxyBypass()
    {
        Assert.True(AiCustomProviders.TryNormalizeBaseUrl("http://127.0.0.2:8080/v1", out _));
        Assert.True(AiCustomProviders.TryNormalizeBaseUrl("http://[::ffff:127.0.0.1]:8080/v1", out _));
        Assert.False(AiCustomProviders.TryNormalizeBaseUrl("http://127.0.0.2.example.com/v1", out _));
    }

    [Fact]
    public async Task AiErrorMapperUsesMessageNotJsonKeywordsForRegionAndSystemRole()
    {
        var handler = new FakeHandler();
        var ai = new AiService(Config(), handler);
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize = (_, _) => Task.FromResult<FirebaseSession?>(null);
        var openAi = new AiProviderSettings("openai", "sk-user-key-123456", "gpt-5.4-mini", ConsentGranted: true);
        async Task<AiError> ErrorFor(string json, int status = 400)
        {
            handler.Responder = (_, _) => JsonResponse(json, status);
            return (await Assert.ThrowsAsync<AiException>(() =>
                ai.RunAsync(new AiRequest(AiTasks.Summarize, "text"), openAi, authorize))).Code;
        }
        Assert.Equal(AiError.QuotaExceeded, await ErrorFor("{\"error\":{\"message\":\"quota allocation exceeded\"}}"));
        Assert.Equal(AiError.ModelNotFound, await ErrorFor("{\"error\":{\"message\":\"System model is invalid\"}}"));
        Assert.Equal(AiError.RegionBlocked, await ErrorFor("{\"error\":{\"message\":\"Country or region not supported\"}}"));
    }

    [Fact]
    public async Task AiServiceListModelsMissingEndpointIsUnavailableNotModelMissing()
    {
        var handler = new FakeHandler();
        var ai = new AiService(Config(), handler);
        handler.Responder = (_, _) => JsonResponse("{\"error\":{\"message\":\"Not Found\"}}", 404);
        AiException ex = await Assert.ThrowsAsync<AiException>(() =>
            ai.ListModelsAsync("openai", "sk-user-key-123456"));
        Assert.Equal(AiError.ModelListUnavailable, ex.Code);
    }
}
