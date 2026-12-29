using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TypeFlow.Core;
using Xunit;

namespace TypeFlow.Tests;

public sealed class FeatureTests
{
    private static string TempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "TypeFlowTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static LayoutConverter FaConverter() => new(1065, ignoreUpperCase: true);

    // ------------------------------------------------------------------ Batch

    [Fact]
    public void BatchConvertDoesNotOverwriteAndPreservesLineEndings()
    {
        string dir = TempDir();
        try
        {
            string source = Path.Combine(dir, "note.txt");
            string outputDir = Path.Combine(dir, "out");
            byte[] original = new UTF8Encoding(false).GetBytes("sghl nkdh\r\nsghl");
            File.WriteAllBytes(source, original);
            var service = new BatchConversionService();
            var inputs = BatchConversionService.ExpandInputs(new[] { source }, true);
            BatchReport report = service.Run(inputs, outputDir, new BatchOptions
            {
                Mode = BatchMode.ConvertLayout,
                Converter = FaConverter()
            });

            Assert.False(report.Cancelled);
            Assert.Equal(1, report.Converted);
            BatchFileResult result = Assert.Single(report.Results);
            Assert.Equal(BatchFileStatus.Converted, result.Status);
            Assert.NotEqual(source, result.OutputPath);
            Assert.Equal(original, File.ReadAllBytes(source));
            string converted = File.ReadAllText(result.OutputPath!, Encoding.UTF8);
            Assert.Equal("سلام دنیا\r\nسلام", converted);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void BatchSubtitleConversionKeepsIndexAndTiming()
    {
        string dir = TempDir();
        try
        {
            string srt = Path.Combine(dir, "sub.srt");
            string vtt = Path.Combine(dir, "sub.vtt");
            File.WriteAllText(srt, "1\r\n00:00:01,000 --> 00:00:02,500\r\nsghl nkdh\r\n\r\n2\r\n00:00:03,000 --> 00:00:04,000\r\nHello\r\n", new UTF8Encoding(false));
            File.WriteAllText(vtt, "WEBVTT\n\ncue-1\n00:00:01.000 --> 00:00:02.000\nsghl nkdh\n", new UTF8Encoding(false));
            string outDir = Path.Combine(dir, "out");
            var inputs = BatchConversionService.ExpandInputs(new[] { dir }, false);
            BatchReport report = new BatchConversionService().Run(inputs, outDir, new BatchOptions
            {
                Mode = BatchMode.ConvertLayout,
                Converter = FaConverter()
            });
            Assert.Equal(2, report.Converted);
            string srtOut = File.ReadAllText(Path.Combine(outDir, "sub.srt"));
            Assert.Contains("1\r\n00:00:01,000 --> 00:00:02,500\r\nسلام دنیا\r\n", srtOut);
            Assert.Contains("2\r\n00:00:03,000 --> 00:00:04,000\r\n", srtOut);
            string vttOut = File.ReadAllText(Path.Combine(outDir, "sub.vtt"));
            Assert.Contains("WEBVTT\n\ncue-1\n00:00:01.000 --> 00:00:02.000\nسلام دنیا\n", vttOut);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void BatchPreservesBomAndUsesLegacyFallbackEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        string dir = TempDir();
        try
        {
            string bomFile = Path.Combine(dir, "bom.txt");
            byte[] bom = { 0xEF, 0xBB, 0xBF };
            File.WriteAllBytes(bomFile, bom.Concat(new UTF8Encoding(false).GetBytes("sghl")).ToArray());

            string legacy = Path.Combine(dir, "legacy.txt");
            byte[] legacyBytes = Encoding.GetEncoding(1256).GetBytes("سلام");
            File.WriteAllBytes(legacy, legacyBytes);

            string outDir = Path.Combine(dir, "out");
            var inputs = BatchConversionService.ExpandInputs(new[] { dir }, false);
            BatchReport report = new BatchConversionService().Run(inputs, outDir, new BatchOptions
            {
                Mode = BatchMode.ConvertLayout,
                Converter = FaConverter(),
                LegacyCodePage = 1256
            });
            Assert.Equal(2, report.Converted);

            byte[] bomOut = File.ReadAllBytes(Path.Combine(outDir, "bom.txt"));
            Assert.Equal(bom, bomOut.Take(3).ToArray());
            Assert.Equal("سلام", new UTF8Encoding(false).GetString(bomOut, 3, bomOut.Length - 3));

            byte[] legacyOut = File.ReadAllBytes(Path.Combine(outDir, "legacy.txt"));
            Assert.Equal("sghl", Encoding.GetEncoding(1256).GetString(legacyOut));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void BatchSkipsUnsupportedAndLargeFilesAndMakesUniqueNames()
    {
        string dir = TempDir();
        try
        {
            string inputDir = Path.Combine(dir, "in");
            string outDir = Path.Combine(dir, "out");
            Directory.CreateDirectory(inputDir);
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(inputDir, "a.txt"), "sghl");
            File.WriteAllBytes(Path.Combine(inputDir, "blob.bin"), new byte[] { 1, 2, 3 });
            File.WriteAllText(Path.Combine(inputDir, "big.txt"), new string('x', 100));
            File.WriteAllText(Path.Combine(outDir, "a.txt"), "existing");

            var inputs = new List<BatchInputFile>
            {
                new(Path.Combine(inputDir, "a.txt"), "a.txt"),
                new(Path.Combine(inputDir, "blob.bin"), "blob.bin"),
                new(Path.Combine(inputDir, "big.txt"), "big.txt")
            };
            BatchReport report = new BatchConversionService().Run(inputs, outDir, new BatchOptions
            {
                Mode = BatchMode.ConvertLayout,
                Converter = FaConverter(),
                MaxFileBytes = 50
            });
            Assert.Equal(1, report.Converted);
            Assert.Equal(2, report.Skipped);
            Assert.True(File.Exists(Path.Combine(outDir, "a (2).txt")));
            Assert.Equal("existing", File.ReadAllText(Path.Combine(outDir, "a.txt")));
            Assert.Equal(BatchReason.UnsupportedExtension, report.Results.First(r => r.SourcePath.EndsWith("blob.bin")).Reason);
            Assert.Equal(BatchReason.TooLarge, report.Results.First(r => r.SourcePath.EndsWith("big.txt")).Reason);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void BatchCaseNeverErasesTextReverseKeepsLfAndCsvKeepsStructure()
    {
        var options = new BatchOptions { Mode = BatchMode.UpperLower };
        Assert.Equal("123 ABC", BatchConversionService.ConvertContent("note.txt", "123 abc", options));
        Assert.Equal("سلام دنیا 123", BatchConversionService.ConvertContent("note.txt", "سلام دنیا 123", options));

        var reverse = new BatchOptions { Mode = BatchMode.Reverse, IgnoreEnglishWhenReverse = true };
        string reversed = BatchConversionService.ConvertContent("note.txt", "Hello World\nSecond line", reverse);
        Assert.Equal("World Hello\nline Second", reversed);
        Assert.DoesNotContain("\r", reversed);

        var convert = new BatchOptions { Mode = BatchMode.ConvertLayout, Converter = FaConverter() };
        string csv = BatchConversionService.ConvertContent("data.csv", "name,age\r\n\"Hello,World\",x", convert);
        Assert.Equal(3, csv.Count(c => c == ','));
        Assert.Equal(2, csv.Count(c => c == '"'));
        Assert.Contains("\r\n", csv);
        Assert.NotEqual("name,age\r\n\"Hello,World\",x", csv);
    }

    [Fact]
    public void BatchOverwriteOnlyWhenRequestedAndCancellationStops()
    {
        string dir = TempDir();
        try
        {
            string source = Path.Combine(dir, "a.txt");
            File.WriteAllText(source, "sghl");
            BatchReport run = new BatchConversionService().Run(
                new[] { new BatchInputFile(source, "a.txt") }, string.Empty, new BatchOptions
                {
                    Mode = BatchMode.ConvertLayout,
                    Converter = FaConverter(),
                    OverwriteOriginals = true
                });
            Assert.Equal(1, run.Converted);
            Assert.Equal("سلام", File.ReadAllText(source));
            Assert.Equal(source, run.Results[0].OutputPath);

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            BatchReport cancelled = new BatchConversionService().Run(
                new[] { new BatchInputFile(source, "a.txt") }, dir, new BatchOptions
                {
                    Mode = BatchMode.ConvertLayout,
                    Converter = FaConverter()
                }, cancellationToken: cts.Token);
            Assert.True(cancelled.Cancelled);
            Assert.Empty(cancelled.Results);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // ------------------------------------------------------------------ Backup

    private static AppSettings SampleSettings()
    {
        var settings = new AppSettings
        {
            Theme = AppSettings.ThemePaperInk,
            FontScale = 1.15,
            TranslateToLang = "de",
            OcrLanguage = "en",
            AutoCheckUpdates = true
        };
        settings.Hotkey("convert").Combined = 65657;
        return settings;
    }

    [Fact]
    public void BackupPasswordRoundTripAndWrongPasswordFails()
    {
        var snippets = new[] { "سلام[|]دنیا", "second" };
        byte[] file = BackupService.Create(SampleSettings(), snippets, "1.3.0", BackupProtection.Password, "correct horse battery");
        BackupData restored = BackupService.Restore(file, "correct horse battery");
        Assert.Equal(AppSettings.ThemePaperInk, restored.Settings.Theme);
        Assert.Equal(1.15, restored.Settings.FontScale);
        Assert.Equal("de", restored.Settings.TranslateToLang);
        Assert.Equal(65657, restored.Settings.Hotkey("convert").Combined);
        Assert.Equal("en", restored.Settings.OcrLanguage);
        Assert.True(restored.Settings.AutoCheckUpdates);
        Assert.Equal(2, restored.Snippets.Count);
        Assert.Equal("second", restored.Snippets[1]);
        Assert.Equal("1.3.0", restored.AppVersion);

        BackupException noPassword = Assert.Throws<BackupException>(() => BackupService.Restore(file));
        Assert.Equal(BackupError.PasswordRequired, noPassword.Code);
        BackupException wrong = Assert.Throws<BackupException>(() => BackupService.Restore(file, "wrong password!"));
        Assert.Equal(BackupError.WrongPasswordOrCorrupt, wrong.Code);
        Assert.Throws<ArgumentException>(() => BackupService.Create(SampleSettings(), snippets, "1.3.0", BackupProtection.Password, "short"));
    }

    [Fact]
    public void BackupTamperingIsDetected()
    {
        byte[] file = BackupService.Create(SampleSettings(), new[] { "one" }, "1.3.0", BackupProtection.Password, "correct horse battery");
        BackupEnvelope backupEnvelope = JsonSerializer.Deserialize<BackupEnvelope>(file)!;
        char[] chars = backupEnvelope.Ciphertext!.ToCharArray();
        chars[0] = chars[0] == 'A' ? 'B' : 'A';
        backupEnvelope.Ciphertext = new string(chars);
        byte[] tampered = JsonSerializer.SerializeToUtf8Bytes(backupEnvelope);
        BackupException ex = Assert.Throws<BackupException>(() => BackupService.Restore(tampered, "correct horse battery"));
        Assert.Equal(BackupError.WrongPasswordOrCorrupt, ex.Code);

        string envelope = Encoding.UTF8.GetString(file).Replace("\"Version\": 1", "\"Version\": 99");
        BackupException version = Assert.Throws<BackupException>(() => BackupService.Restore(Encoding.UTF8.GetBytes(envelope), "correct horse battery"));
        Assert.Equal(BackupError.UnsupportedVersion, version.Code);
    }

    [Fact]
    public void BackupDpapiRoundTripWorksOnWindows()
    {
        if (!OperatingSystem.IsWindows()) return;
        byte[] file = BackupService.Create(SampleSettings(), new[] { "متن" }, "1.3.0", BackupProtection.Dpapi);
        BackupData restored = BackupService.Restore(file, "ignored-for-dpapi");
        Assert.Equal(AppSettings.ThemePaperInk, restored.Settings.Theme);
        Assert.Equal("متن", restored.Snippets[0]);
        byte[] tampered = (byte[])file.Clone();
        tampered[^8] ^= 0x01;
        Assert.Throws<BackupException>(() => BackupService.Restore(tampered));
    }

    [Fact]
    public void BackupNormalizesSettingsAndCapsSnippets()
    {
        var raw = new AppSettings { Theme = "bogus", FontScale = 99, OcrLanguage = "xx", SecondaryLang = 1037 };
        raw.Windows["bad"] = new WindowPlacement { Width = double.NaN, Height = 100 };
        var snippets = Enumerable.Range(0, 600).Select(i => i == 0 ? new string('a', 20000) : "s" + i).ToList();
        byte[] file = BackupService.Create(raw, snippets, "1.3.0", BackupProtection.Password, "correct horse battery");
        BackupData restored = BackupService.Restore(file, "correct horse battery");
        Assert.Equal(AppSettings.DefaultTheme, restored.Settings.Theme);
        Assert.Equal(AppSettings.MaxFontScale, restored.Settings.FontScale);
        Assert.Equal("fa", restored.Settings.OcrLanguage);
        Assert.Equal(1065, restored.Settings.SecondaryLang);
        Assert.False(restored.Settings.Windows.ContainsKey("bad"));
        Assert.Equal(SnippetStore.MaxItems, restored.Snippets.Count);
        Assert.Equal(SnippetStore.MaxTextLength, restored.Snippets[0].Length);
    }

    [Fact]
    public void BackupSupportsMaximumSnippetPayload()
    {
        var snippets = Enumerable.Range(0, 400).Select(_ => new string('a', SnippetStore.MaxTextLength)).ToList();
        byte[] file = BackupService.Create(new AppSettings(), snippets, "1.3.0", BackupProtection.Password, "correct horse battery");
        BackupData restored = BackupService.Restore(file, "correct horse battery");
        Assert.Equal(400, restored.Snippets.Count);
        Assert.Equal(SnippetStore.MaxTextLength, restored.Snippets[0].Length);
    }

    [Fact]
    public void BackupFileSaveAndInvalidFile()
    {
        string dir = TempDir();
        try
        {
            string path = Path.Combine(dir, "x.tfbak");
            BackupService.SaveFile(path, SampleSettings(), new[] { "a" }, "1.3.0", BackupProtection.Password, "correct horse battery");
            BackupData data = BackupService.RestoreFile(path, "correct horse battery");
            Assert.Equal("a", data.Snippets[0]);

            string bad = Path.Combine(dir, "bad.tfbak");
            File.WriteAllText(bad, "not json");
            Assert.Equal(BackupError.InvalidFile, Assert.Throws<BackupException>(() => BackupService.RestoreFile(bad)).Code);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // ------------------------------------------------------------------ Update

    private static (RSA Rsa, string PublicKey) TestKey()
    {
        RSA rsa = RSA.Create(2048);
        string pub = Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo());
        return (rsa, pub);
    }

    private static byte[] Sign(RSA rsa, byte[] data) => rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);

    private static byte[] ManifestBytes(string version, string sha, long size, string repo = "owner/repo", string? tag = null, string? portableSha = null)
    {
        tag ??= "v" + version;
        portableSha ??= sha;
        string json = $$"""
        {
          "schema": 1,
          "version": "{{version}}",
          "tag": "{{tag}}",
          "publishedAt": "2026-12-24T00:00:00Z",
          "releaseUrl": "https://github.com/{{repo}}/releases/tag/{{tag}}",
          "notes": "Changes\n- item",
          "installer": { "name": "TypeFixer-{{version}}-win64-setup.exe", "sha256": "{{sha}}", "size": {{size}} },
          "portable": { "name": "TypeFixer-{{version}}-win64-portable.zip", "sha256": "{{portableSha}}", "size": {{size}} }
        }
        """;
        return Encoding.UTF8.GetBytes(json);
    }

    [Fact]
    public void NewSettingsAreNormalizedAndOcrLanguagesMapped()
    {
        AppSettings clean = SettingsStore.Normalize(new AppSettings
        {
            OcrLanguage = " ZH ",
            AutoCheckUpdates = true
        });
        Assert.Equal("zh", clean.OcrLanguage);
        Assert.True(clean.AutoCheckUpdates);

        AppSettings bad = SettingsStore.Normalize(new AppSettings
        {
            OcrLanguage = "xx"
        });
        Assert.Equal("fa", bad.OcrLanguage);
        Assert.False(bad.AutoCheckUpdates);

        Assert.Equal("PhoenixShh/TypeFixer", UpdateConfig.Repository);
        Assert.Equal("PhoenixShh/TypeFixer", UpdateConfig.Resolve(null));
        Assert.Equal("owner/repo", UpdateConfig.Resolve("  owner/repo  "));
        Assert.Equal(string.Empty, UpdateConfig.Resolve("not a repo"));

        foreach (string code in OcrLanguages.Codes)
        {
            Assert.True(OcrLanguages.TryGetModel(code, out string model));
            Assert.False(string.IsNullOrWhiteSpace(model));
        }
        Assert.True(OcrLanguages.TryGetModel("fa", out string faModel));
        Assert.Equal("fas", faModel);
        Assert.True(OcrLanguages.TryGetModel("zh", out string zhModel));
        Assert.Equal("chi_sim", zhModel);
        Assert.False(OcrLanguages.IsSupported("he"));
        Assert.True(OcrLanguages.IsValidImageSize(100, 100));
        Assert.False(OcrLanguages.IsValidImageSize(0, 100));
        Assert.False(OcrLanguages.IsValidImageSize(20000, 100));
        Assert.Equal(AuthenticodeStatus.Valid, AuthenticodeVerifier.Classify(0));
        Assert.Equal(AuthenticodeStatus.NotSigned, AuthenticodeVerifier.Classify(unchecked((int)0x800B0100)));
        Assert.Equal(AuthenticodeStatus.Invalid, AuthenticodeVerifier.Classify(unchecked((int)0x80096010)));
        Assert.Equal(AuthenticodeStatus.Untrusted, AuthenticodeVerifier.Classify(unchecked((int)0x800B0109)));
    }

    [Fact]
    public void SemVerParsingAndComparison()
    {
        Assert.True(SemVer.TryParse("1.3.0", out SemVer a));
        Assert.True(SemVer.TryParse("1.10.2", out SemVer b));
        Assert.True(a.CompareTo(b) < 0);
        Assert.True(SemVer.TryParse("2.0.0", out SemVer c) && c.CompareTo(b) > 0);
        Assert.False(SemVer.TryParse("1.3", out _));
        Assert.False(SemVer.TryParse("v1.3.0", out _));
        Assert.False(SemVer.TryParse("1.3.0-beta", out _));
    }

    [Fact]
    public void RepositoryAndUrlPolicyRejectsUnsafeTargets()
    {
        Assert.True(UpdateUrlPolicy.IsValidRepository("owner/repo"));
        Assert.True(UpdateUrlPolicy.IsValidRepository("PhoenixShh/TypeFixer"));
        Assert.False(UpdateUrlPolicy.IsValidRepository("owner"));
        Assert.False(UpdateUrlPolicy.IsValidRepository("owner/"));
        Assert.False(UpdateUrlPolicy.IsValidRepository("../repo"));
        Assert.False(UpdateUrlPolicy.IsValidRepository("owner/.."));
        Assert.False(UpdateUrlPolicy.IsValidRepository("owner/repo?x=1"));

        Uri latest = UpdateUrlPolicy.LatestManifestUrl("owner/repo", "update.json");
        Assert.Equal("https://github.com/owner/repo/releases/latest/download/update.json", latest.AbsoluteUri);
        Assert.Throws<UpdateException>(() => UpdateUrlPolicy.LatestManifestUrl("owner/repo", "../x"));

        Uri cdn = UpdateUrlPolicy.ValidateRedirect(latest, "https://release-assets.githubusercontent.com/abc?x=1", "owner/repo");
        Assert.Equal("release-assets.githubusercontent.com", cdn.Host);
        Assert.Throws<UpdateException>(() => UpdateUrlPolicy.ValidateRedirect(latest, "http://github.com/owner/repo/releases/x", "owner/repo"));
        Assert.Throws<UpdateException>(() => UpdateUrlPolicy.ValidateRedirect(latest, "https://github.com.evil.example/x", "owner/repo"));
        Assert.Throws<UpdateException>(() => UpdateUrlPolicy.ValidateRedirect(latest, "https://github.com/other/repo/releases/x", "owner/repo"));
    }

    [Fact]
    public void ManifestSignatureAndValidation()
    {
        (RSA rsa, string pub) = TestKey();
        using (rsa)
        {
            byte[] manifest = ManifestBytes("1.3.0", new string('a', 64), 1234);
            byte[] signature = Sign(rsa, manifest);
            Assert.True(UpdateTrust.VerifyManifest(manifest, signature, pub));
            byte[] changed = (byte[])manifest.Clone();
            changed[10] ^= 1;
            Assert.False(UpdateTrust.VerifyManifest(changed, signature, pub));
            (RSA other, string otherPub) = TestKey();
            using (other) Assert.False(UpdateTrust.VerifyManifest(manifest, signature, otherPub));

            UpdateManifest parsed = UpdateManifestParser.Parse(manifest, "owner/repo");
            Assert.Equal("1.3.0", parsed.Version);
            Assert.Equal("v1.3.0", parsed.Tag);
            Assert.Equal(1234, parsed.Installer!.Size);
            Assert.Equal("Changes\n- item", parsed.Notes);

            byte[] badTag = ManifestBytes("1.3.0", new string('a', 64), 1234, tag: "v1.4.0");
            Assert.Equal(UpdateError.InvalidManifest, Assert.Throws<UpdateException>(() => UpdateManifestParser.Parse(badTag, "owner/repo")).Code);
            byte[] badRepo = ManifestBytes("1.3.0", new string('a', 64), 1234, repo: "evil/repo");
            Assert.Equal(UpdateError.InvalidManifest, Assert.Throws<UpdateException>(() => UpdateManifestParser.Parse(badRepo, "owner/repo")).Code);
            string badName = Encoding.UTF8.GetString(ManifestBytes("1.4.0", new string('a', 64), 1234)).Replace("TypeFixer-1.4.0-win64-setup.exe", "../evil.exe");
            Assert.Equal(UpdateError.InvalidManifest, Assert.Throws<UpdateException>(() => UpdateManifestParser.Parse(Encoding.UTF8.GetBytes(badName), "owner/repo")).Code);
        }
    }

    private sealed class InlineProgress<T> : IProgress<T>
    {
        public List<T> Values { get; } = new();
        public void Report(T value) => Values.Add(value);
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
        public List<Uri> Requests { get; } = new();
        public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(_responder(request));
        }
    }

    private static HttpResponseMessage Bytes(byte[] data, HttpStatusCode code = HttpStatusCode.OK)
        => new(code) { Content = new ByteArrayContent(data) };

    private static HttpResponseMessage Redirect(string location)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Found);
        response.Headers.Location = new Uri(location, UriKind.Absolute);
        return response;
    }

    private static byte[] AssetBytes(string content) => Encoding.UTF8.GetBytes(content);

    private static string Sha256Hex(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    [Fact]
    public async Task UpdateCheckVerifiesSignatureAndRedirects()
    {
        (RSA rsa, string pub) = TestKey();
        using (rsa)
        {
            byte[] asset = AssetBytes("setup-binary");
            byte[] manifest = ManifestBytes("1.3.0", Sha256Hex(asset), asset.Length);
            byte[] signature = Sign(rsa, manifest);
            var handler = new FakeHandler(req =>
            {
                Uri uri = req.RequestUri!;
                if (uri.Host == "github.com")
                {
                    string file = uri.AbsolutePath.EndsWith(".sig", StringComparison.Ordinal) ? "update.json.sig" : "update.json";
                    return Redirect("https://release-assets.githubusercontent.com/" + file);
                }
                if (uri.AbsolutePath.EndsWith("update.json", StringComparison.Ordinal))
                    return Bytes(manifest);
                if (uri.AbsolutePath.EndsWith("update.json.sig", StringComparison.Ordinal))
                    return Bytes(Encoding.UTF8.GetBytes(Convert.ToBase64String(signature)));
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });
            using var client = new UpdateClient("owner/repo", "1.2.0", handler,
                (m, s) => UpdateTrust.VerifyManifest(m, s, pub));
            UpdateCheckResult check = await client.CheckAsync("1.2.0");
            Assert.True(check.UpdateAvailable);
            Assert.Equal("1.3.0", check.LatestVersion.ToString());
            Assert.Contains(handler.Requests, u => u.Host == "release-assets.githubusercontent.com");

            UpdateCheckResult same = await client.CheckAsync("1.3.0");
            Assert.False(same.UpdateAvailable);
        }
    }

    [Fact]
    public async Task UpdateCheckRejectsBadSignatureAndBadRedirect()
    {
        (RSA rsa, string pub) = TestKey();
        using (rsa)
        {
            byte[] manifest = ManifestBytes("1.3.0", new string('a', 64), 10);
            var badSigHandler = new FakeHandler(req =>
                req.RequestUri!.AbsolutePath.EndsWith("/update.json", StringComparison.Ordinal)
                    ? Bytes(manifest)
                    : Bytes(Encoding.UTF8.GetBytes(Convert.ToBase64String(new byte[256]))));
            using var badSig = new UpdateClient("owner/repo", "1.2.0", badSigHandler,
                (m, s) => UpdateTrust.VerifyManifest(m, s, pub));
            UpdateException ex = await Assert.ThrowsAsync<UpdateException>(() => badSig.CheckAsync("1.2.0"));
            Assert.Equal(UpdateError.InvalidSignature, ex.Code);

            var badRedirect = new FakeHandler(_ => Redirect("https://evil.example/update.json"));
            using var badRedirectClient = new UpdateClient("owner/repo", "1.2.0", badRedirect,
                (m, s) => UpdateTrust.VerifyManifest(m, s, pub));
            UpdateException ex2 = await Assert.ThrowsAsync<UpdateException>(() => badRedirectClient.CheckAsync("1.2.0"));
            Assert.Equal(UpdateError.InvalidResponse, ex2.Code);
        }
    }

    [Fact]
    public async Task UpdateDownloadVerifiesHashAndSize()
    {
        (RSA rsa, string pub) = TestKey();
        using (rsa)
        {
            byte[] asset = AssetBytes("setup-binary-content");
            byte[] manifestBytes = ManifestBytes("1.3.0", Sha256Hex(asset), asset.Length);
            byte[] sig = Sign(rsa, manifestBytes);
            UpdateManifest manifest = UpdateManifestParser.Parse(manifestBytes, "owner/repo");

            var handler = new FakeHandler(req =>
            {
                Uri uri = req.RequestUri!;
                if (uri.Host == "github.com")
                    return Redirect("https://release-assets.githubusercontent.com/asset");
                return Bytes(asset);
            });

            string dir = TempDir();
            try
            {
                using var client = new UpdateClient("owner/repo", "1.2.0", handler,
                    (m, s) => UpdateTrust.VerifyManifest(m, s, pub));
                var progress = new InlineProgress<UpdateDownloadProgress>();
                UpdateDownloadedFile file = await client.DownloadAsync(manifest, portable: false, dir, progress);
                Assert.Equal(asset, File.ReadAllBytes(file.FilePath));
                Assert.Equal(Sha256Hex(asset), file.Sha256);
                Assert.True(progress.Values.Count > 0);
                if (OperatingSystem.IsWindows())
                {
                    // Downloaded installers carry the Mark-of-the-Web (Internet zone) for SmartScreen.
                    string zone = File.ReadAllText(file.FilePath + ":Zone.Identifier");
                    Assert.Contains("ZoneId=3", zone);
                }

                byte[] tampered = (byte[])asset.Clone();
                tampered[0] ^= 0xFF;
                string tamperDir = TempDir();
                try
                {
                    var tamperHandler = new FakeHandler(req =>
                        req.RequestUri!.Host == "github.com" ? Redirect("https://objects.githubusercontent.com/asset") : Bytes(tampered));
                    using var tamperClient = new UpdateClient("owner/repo", "1.2.0", tamperHandler);
                    UpdateException ex = await Assert.ThrowsAsync<UpdateException>(() => tamperClient.DownloadAsync(manifest, false, tamperDir));
                    Assert.Equal(UpdateError.HashMismatch, ex.Code);
                    Assert.False(File.Exists(Path.Combine(tamperDir, manifest.Installer!.Name)));
                }
                finally { try { Directory.Delete(tamperDir, true); } catch { } }
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }
    }

    [Fact]
    public void BatchExplicitEncodingStripsMatchingBom()
    {
        byte[] utf8Bom = { 0xEF, 0xBB, 0xBF };
        byte[] payload = Encoding.UTF8.GetBytes("سلام hello");
        (string text, Encoding encoding, byte[] preamble) = TextFileEncoding.Decode(utf8Bom.Concat(payload).ToArray(), "utf-8", 1256);
        Assert.Equal("سلام hello", text);
        Assert.Equal(65001, encoding.CodePage);
        Assert.Empty(preamble);

        byte[] utf16Bom = { 0xFF, 0xFE };
        (string text16, _, _) = TextFileEncoding.Decode(utf16Bom.Concat(Encoding.Unicode.GetBytes("ab")).ToArray(), "utf-16", 1256);
        Assert.Equal("ab", text16);

        // A BOM of another encoding is not stripped when the explicit choice differs (even byte count).
        (string utf16FromUtf8Bom, _, _) = TextFileEncoding.Decode(utf8Bom.Concat(Encoding.UTF8.GetBytes("xyz")).ToArray(), "utf-16", 1256);
        Assert.NotEqual("xyz", utf16FromUtf8Bom);
    }
}
