using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TypeFlow.Core;

public readonly record struct SemVer(int Major, int Minor, int Patch) : IComparable<SemVer>
{
    private static readonly Regex Pattern = new(@"^(\d{1,9})\.(\d{1,9})\.(\d{1,9})$", RegexOptions.Compiled);

    public static bool TryParse(string? text, out SemVer version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        Match match = Pattern.Match(text.Trim());
        if (!match.Success) return false;
        if (!int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int major) ||
            !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int minor) ||
            !int.TryParse(match.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int patch))
            return false;
        version = new SemVer(major, minor, patch);
        return true;
    }

    public int CompareTo(SemVer other)
    {
        int c = Major.CompareTo(other.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(other.Minor);
        return c != 0 ? c : Patch.CompareTo(other.Patch);
    }

    public override string ToString() => $"{Major}.{Minor}.{Patch}";
}

public enum UpdateError
{
    InvalidRepository,
    Network,
    InvalidResponse,
    InvalidSignature,
    InvalidManifest,
    DownloadFailed,
    HashMismatch,
    SizeMismatch,
    Cancelled
}

public sealed class UpdateException : Exception
{
    public UpdateError Code { get; }
    public UpdateException(UpdateError code, string message, Exception? inner = null) : base(message, inner) => Code = code;
}

public sealed class UpdateAsset
{
    public string Name { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public long Size { get; set; }
}

public sealed class UpdateManifest
{
    public int Schema { get; set; }
    public string Version { get; set; } = string.Empty;
    public string Tag { get; set; } = string.Empty;
    public string PublishedAt { get; set; } = string.Empty;
    public string ReleaseUrl { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public UpdateAsset? Installer { get; set; }
    public UpdateAsset? Portable { get; set; }
}

public sealed record UpdateCheckResult(UpdateManifest Manifest, SemVer LatestVersion, SemVer CurrentVersion)
{
    public bool UpdateAvailable => LatestVersion.CompareTo(CurrentVersion) > 0;
}

public sealed record UpdateDownloadProgress(long Received, long Total);

public sealed record UpdateDownloadedFile(string FilePath, UpdateAsset Asset, string Sha256);

/// <summary>Pinned RSA update key. The private key exists only in GitHub Secrets / ignored local files.</summary>
public static class UpdateTrust
{
    public const string PublicKeyBase64 = "MIICIjANBgkqhkiG9w0BAQEFAAOCAg8AMIICCgKCAgEAnba1YJByHt5Ja3IBzrkocXb6Gek7dZW8SsMO0NH4ZeWZtaEwkqBV7tlhlSiE3VxIKS/kM/tukTxwczF29VSKIquCcU9HB8ROFTdoKOrDUGSOQjkFyzD0PR7NzwJNpJKcwWsdQchDSaRj/e3KD21W7jjeslzwh/ZVDvd/+WpbfuqrCmwJl+BNziW1hNdSUqWBFGfkv+tY8eOK9Rff5giwhSfDHT9E6UKjbc+R1GgUwDzV2qnXh1xaZL4Ea/mN0l5dK7FiO6OOiWvO3zsGgmek8oeCmvQWNsTdi+7homBqg1NN0HND3ZLFqeoFUgEdj1f57PdjtkM+QI8qBl9B97RF/08umXgBfY0bx7wi3gofUml4m+8C/FjU8RdbsNaNStqZB6aQ6pLWUToqBD0TPKlmGNnHA0PeQ19e9n6zzv16ihBXyh4LfxLVsK+qp6JUZOf8i2r2eaBx/6tG8TQ/Yx+KoCCE4jdsmAgw2zmug9J1MeptbI19KugEYlUOqMlElA6kgoHxwCZKsrieSMNWB2bscRQld1BUMTV2ZJsj/wHEerWgV/zvf8kAeU/fUsvNCMg0SkUcAymgLjXy0yEx5vtWeZHY5tLvaJJJeu3rbbrb/L5VnxGss3GyWyMDA5+fZsVYa6GBA657E/UA9IbANzfdG5TqelaWH/A7VCTUwMVRBvsCAwEAAQ==";

    public static bool VerifyManifest(byte[] manifestBytes, byte[] signature)
        => VerifyManifest(manifestBytes, signature, PublicKeyBase64);

    public static bool VerifyManifest(byte[] manifestBytes, byte[] signature, string publicKeyBase64)
    {
        if (manifestBytes is null || manifestBytes.Length == 0 || signature is null || signature.Length == 0) return false;
        try
        {
            using RSA rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64), out _);
            return rsa.VerifyData(manifestBytes, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        }
        catch
        {
            return false;
        }
    }

    public static byte[] DecodeSignature(byte[] signatureFileBytes)
    {
        try
        {
            string text = Encoding.UTF8.GetString(signatureFileBytes).Trim();
            return Convert.FromBase64String(text);
        }
        catch (FormatException ex)
        {
            throw new UpdateException(UpdateError.InvalidSignature, "Update signature is not valid base64.", ex);
        }
    }
}

/// <summary>
/// GitHub repository used for update checks. It is fixed at build time (AssemblyMetadata) so the
/// user never has to know or edit it; an explicit build parameter can override it.
/// </summary>
public static class UpdateConfig
{
    public const string DefaultRepository = "PhoenixDev/TypeFixer";
    public const string MetadataKey = "UpdateRepository";

    public static string Repository { get; } = Resolve(ReadMetadata());

    public static string Resolve(string? configured)
    {
        if (configured is null) return DefaultRepository;
        string value = configured.Trim();
        return UpdateUrlPolicy.IsValidRepository(value) ? value : string.Empty;
    }

    private static string? ReadMetadata()
    {
        foreach (object attribute in typeof(UpdateConfig).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false))
        {
            if (attribute is System.Reflection.AssemblyMetadataAttribute metadata &&
                string.Equals(metadata.Key, MetadataKey, StringComparison.Ordinal))
                return metadata.Value;
        }
        return null;
    }
}

public static class UpdateManifestParser
{
    public const int CurrentSchema = 1;
    public const long MaxAssetBytes = 250L * 1024 * 1024;
    private static readonly Regex AssetNamePattern = new(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$", RegexOptions.Compiled);
    private static readonly Regex Sha256Pattern = new(@"^[0-9a-fA-F]{64}$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        MaxDepth = 16
    };

    public static UpdateManifest Parse(byte[] manifestBytes, string repository)
    {
        if (!UpdateUrlPolicy.IsValidRepository(repository))
            throw new UpdateException(UpdateError.InvalidRepository, "The GitHub repository setting is invalid.");
        UpdateManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<UpdateManifest>(manifestBytes, JsonOptions);
        }
        catch (Exception ex)
        {
            throw new UpdateException(UpdateError.InvalidManifest, "Update manifest is not valid JSON.", ex);
        }
        return Validate(manifest, repository);
    }

    public static UpdateManifest Validate(UpdateManifest? manifest, string repository)
    {
        if (manifest is null || manifest.Schema != CurrentSchema)
            throw new UpdateException(UpdateError.InvalidManifest, "Unsupported update manifest schema.");
        if (!SemVer.TryParse(manifest.Version, out SemVer version))
            throw new UpdateException(UpdateError.InvalidManifest, "Update manifest version is invalid.");
        if (!string.Equals(manifest.Tag, "v" + version, StringComparison.Ordinal))
            throw new UpdateException(UpdateError.InvalidManifest, "Update manifest tag does not match the version.");

        if (!TryParseReleaseUrl(manifest.ReleaseUrl, repository, manifest.Tag))
            throw new UpdateException(UpdateError.InvalidManifest, "Update manifest release URL is invalid.");

        manifest.Version = version.ToString();
        manifest.Notes = SanitizeNotes(manifest.Notes);
        manifest.PublishedAt = string.IsNullOrWhiteSpace(manifest.PublishedAt) ? string.Empty : manifest.PublishedAt.Trim();
        if (manifest.PublishedAt.Length > 64) manifest.PublishedAt = manifest.PublishedAt[..64];

        ValidateAsset(manifest.Installer, ".exe", "installer");
        ValidateAsset(manifest.Portable, ".zip", "portable");
        return manifest;
    }

    private static bool TryParseReleaseUrl(string? value, string repository, string tag)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps || !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)) return false;
        if (uri.Query.Length != 0 || uri.Fragment.Length != 0) return false;
        string expected = $"/{repository}/releases/tag/{tag}";
        return uri.AbsolutePath.Equals(expected, StringComparison.OrdinalIgnoreCase);
    }

    private static string SanitizeNotes(string? notes)
    {
        if (string.IsNullOrEmpty(notes)) return string.Empty;
        string clean = notes.Replace("\0", string.Empty).Replace("\r\n", "\n").Trim();
        return clean.Length > 8000 ? clean[..8000] : clean;
    }

    private static void ValidateAsset(UpdateAsset? asset, string expectedExtension, string label)
    {
        if (asset is null)
            throw new UpdateException(UpdateError.InvalidManifest, $"Manifest is missing the {label} asset.");
        if (string.IsNullOrEmpty(asset.Name) || !AssetNamePattern.IsMatch(asset.Name) ||
            asset.Name is "." or ".." || Path.GetFileName(asset.Name) != asset.Name ||
            asset.Name.Contains("..", StringComparison.Ordinal) ||
            !asset.Name.EndsWith(expectedExtension, StringComparison.OrdinalIgnoreCase))
            throw new UpdateException(UpdateError.InvalidManifest, $"Manifest {label} asset name is invalid.");
        if (!Sha256Pattern.IsMatch(asset.Sha256 ?? string.Empty))
            throw new UpdateException(UpdateError.InvalidManifest, $"Manifest {label} hash is invalid.");
        if (asset.Size <= 0 || asset.Size > MaxAssetBytes)
            throw new UpdateException(UpdateError.InvalidManifest, $"Manifest {label} size is invalid.");
        asset.Sha256 = asset.Sha256!.ToLowerInvariant();
        asset.Name = asset.Name.Trim();
    }
}

public static class UpdateUrlPolicy
{
    private static readonly Regex RepoPattern = new(
        @"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,37}[A-Za-z0-9])?/[A-Za-z0-9._-]{1,100}$",
        RegexOptions.Compiled);

    private static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
        "github-releases.githubusercontent.com"
    };

    public static bool IsValidRepository(string? repository)
    {
        if (string.IsNullOrWhiteSpace(repository)) return false;
        string value = repository.Trim();
        if (!RepoPattern.IsMatch(value)) return false;
        string repoPart = value[(value.IndexOf('/') + 1)..];
        return repoPart is not "." and not ".." && !repoPart.EndsWith('.');
    }

    public static Uri LatestManifestUrl(string repository, string fileName)
    {
        EnsureRepository(repository);
        if (fileName is not ("update.json" or "update.json.sig"))
            throw new UpdateException(UpdateError.InvalidManifest, "Unsupported update manifest file name.");
        return new Uri($"https://github.com/{repository}/releases/latest/download/{fileName}", UriKind.Absolute);
    }

    public static Uri AssetDownloadUrl(string repository, string tag, string assetName)
    {
        EnsureRepository(repository);
        if (tag.Length == 0 || tag.Length > 64 || !tag.All(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_'))
            throw new UpdateException(UpdateError.InvalidManifest, "Update tag is invalid.");
        if (assetName.Length == 0 || assetName.Any(c => !(char.IsLetterOrDigit(c) || c is '.' or '-' or '_')))
            throw new UpdateException(UpdateError.InvalidManifest, "Update asset name is invalid.");
        return new Uri($"https://github.com/{repository}/releases/download/{tag}/{assetName}", UriKind.Absolute);
    }

    public static Uri ValidateRedirect(Uri current, string? location, string repository)
    {
        if (string.IsNullOrWhiteSpace(location))
            throw new UpdateException(UpdateError.InvalidResponse, "GitHub redirected without a location.");
        if (!Uri.TryCreate(current, location, out Uri? next))
            throw new UpdateException(UpdateError.InvalidResponse, "GitHub returned an invalid redirect.");
        ValidateUri(next, repository, isInitialGitHubRequest: false);
        if (next.Scheme != Uri.UriSchemeHttps || !AllowedHosts.Contains(next.Host))
            throw new UpdateException(UpdateError.InvalidResponse, "Redirect host is not allowed.");
        return next;
    }

    public static void ValidateInitialUri(Uri uri, string repository)
    {
        ValidateUri(uri, repository, isInitialGitHubRequest: true);
    }

    private static void ValidateUri(Uri uri, string repository, bool isInitialGitHubRequest)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps)
            throw new UpdateException(UpdateError.InvalidResponse, "Only HTTPS URLs are allowed.");
        if (!string.IsNullOrEmpty(uri.UserInfo))
            throw new UpdateException(UpdateError.InvalidResponse, "URLs with credentials are not allowed.");
        if (!uri.IsDefaultPort || uri.Port != 443)
            throw new UpdateException(UpdateError.InvalidResponse, "Non-standard ports are not allowed.");
        if (!AllowedHosts.Contains(uri.Host))
            throw new UpdateException(UpdateError.InvalidResponse, "Host is not allowed.");
        if (string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
        {
            string prefix = $"/{repository}/releases/";
            if (!uri.AbsolutePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new UpdateException(UpdateError.InvalidResponse, "URL does not belong to the configured repository.");
            if (!uri.AbsolutePath.StartsWith("/", StringComparison.Ordinal) || uri.AbsolutePath.Contains("..", StringComparison.Ordinal))
                throw new UpdateException(UpdateError.InvalidResponse, "URL path is not allowed.");
        }
    }

    private static void EnsureRepository(string repository)
    {
        if (!IsValidRepository(repository))
            throw new UpdateException(UpdateError.InvalidRepository, "The GitHub repository setting is invalid.");
    }
}

/// <summary>Downloads and verifies update manifest/assets using pinned-key signatures and SHA-256.</summary>
public sealed class UpdateClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _repository;
    private readonly string _userAgentVersion;
    private readonly bool _ownsHttp;
    private readonly Func<byte[], byte[], bool> _verifySignature;

    public const int MaxManifestBytes = 256 * 1024;
    public const int MaxSignatureBytes = 16 * 1024;
    private const int MaxRedirects = 3;

    public UpdateClient(string repository, string currentVersion, HttpMessageHandler? handler = null,
        Func<byte[], byte[], bool>? verifySignature = null)
    {
        if (!UpdateUrlPolicy.IsValidRepository(repository))
            throw new UpdateException(UpdateError.InvalidRepository, "The GitHub repository setting is invalid.");
        _repository = repository.Trim();
        _userAgentVersion = string.IsNullOrWhiteSpace(currentVersion) ? "0.0.0" : currentVersion.Trim();
        _verifySignature = verifySignature ?? UpdateTrust.VerifyManifest;
        _ownsHttp = handler is null;
        _http = handler is null
            ? new HttpClient(new HttpClientHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.None,
                UseCookies = false
            }, disposeHandler: true)
            {
                Timeout = TimeSpan.FromMinutes(10)
            }
            : new HttpClient(handler, disposeHandler: false)
            {
                Timeout = TimeSpan.FromMinutes(10)
            };
    }

    public async Task<UpdateCheckResult> CheckAsync(string currentVersion, CancellationToken cancellationToken = default)
    {
        if (!SemVer.TryParse(currentVersion, out SemVer current))
            throw new ArgumentException("Current version is not SemVer.", nameof(currentVersion));

        byte[] manifestBytes = await GetBytesAsync(UpdateUrlPolicy.LatestManifestUrl(_repository, "update.json"),
            MaxManifestBytes, "application/json", cancellationToken).ConfigureAwait(false);
        byte[] signatureFile = await GetBytesAsync(UpdateUrlPolicy.LatestManifestUrl(_repository, "update.json.sig"),
            MaxSignatureBytes, "application/octet-stream", cancellationToken).ConfigureAwait(false);
        byte[] signature = UpdateTrust.DecodeSignature(signatureFile);
        if (!_verifySignature(manifestBytes, signature))
            throw new UpdateException(UpdateError.InvalidSignature, "Update manifest signature is invalid.");

        UpdateManifest manifest = UpdateManifestParser.Parse(manifestBytes, _repository);
        if (!SemVer.TryParse(manifest.Version, out SemVer latest))
            throw new UpdateException(UpdateError.InvalidManifest, "Update manifest version is invalid.");
        return new UpdateCheckResult(manifest, latest, current);
    }

    public async Task<UpdateDownloadedFile> DownloadAsync(
        UpdateManifest manifest,
        bool portable,
        string targetDirectory,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        UpdateManifestParser.Validate(manifest, _repository);
        UpdateAsset? asset = portable ? manifest.Portable : manifest.Installer;
        if (asset is null)
            throw new UpdateException(UpdateError.InvalidManifest, "Requested update asset is missing.");
        if (string.IsNullOrWhiteSpace(targetDirectory))
            throw new ArgumentException("A target directory is required.", nameof(targetDirectory));

        string root = Path.GetFullPath(targetDirectory);
        Directory.CreateDirectory(root);
        string targetPath = Path.GetFullPath(Path.Combine(root, asset.Name));
        if (!targetPath.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new UpdateException(UpdateError.InvalidManifest, "Update target path is invalid.");
        // A random part name keeps a pre-planted or concurrently written file from being reused.
        string partPath = targetPath + "." + Guid.NewGuid().ToString("N") + ".part";
        Uri url = UpdateUrlPolicy.AssetDownloadUrl(_repository, manifest.Tag, asset.Name);

        try
        {
            using HttpResponseMessage response = await SendWithRedirectsAsync(url, "application/octet-stream", cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new UpdateException(UpdateError.DownloadFailed, $"GitHub returned HTTP {(int)response.StatusCode}.");
            if (response.Content.Headers.ContentLength is long declared && declared > asset.Size)
                throw new UpdateException(UpdateError.SizeMismatch, "Downloaded file is larger than the signed manifest allows.");

            await using (Stream input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var output = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                byte[] buffer = new byte[81920];
                long received = 0;
                int read;
                while ((read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    received += read;
                    if (received > asset.Size)
                        throw new UpdateException(UpdateError.SizeMismatch, "Downloaded file exceeds the signed manifest size.");
                    output.Write(buffer, 0, read);
                    hash.AppendData(buffer, 0, read);
                    progress?.Report(new UpdateDownloadProgress(received, asset.Size));
                }
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                if (received != asset.Size)
                    throw new UpdateException(UpdateError.SizeMismatch, "Downloaded file size does not match the signed manifest.");
                string actualHash = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
                if (!string.Equals(actualHash, asset.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new UpdateException(UpdateError.HashMismatch, "Downloaded file SHA-256 does not match the signed manifest.");
                output.Close();
                File.Move(partPath, targetPath, overwrite: true);
                MarkOfTheWeb(targetPath);
                return new UpdateDownloadedFile(targetPath, asset, actualHash);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TryDelete(partPath);
            throw new UpdateException(UpdateError.Cancelled, "Update download was cancelled.");
        }
        catch (UpdateException)
        {
            TryDelete(partPath);
            throw;
        }
        catch (Exception ex)
        {
            TryDelete(partPath);
            throw new UpdateException(UpdateError.DownloadFailed, "Update download failed.", ex);
        }
    }

    private async Task<byte[]> GetBytesAsync(Uri start, int maxBytes, string accept, CancellationToken cancellationToken)
    {
        try
        {
            using HttpResponseMessage response = await SendWithRedirectsAsync(start, accept, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new UpdateException(UpdateError.InvalidResponse, $"GitHub returned HTTP {(int)response.StatusCode}.");
            if (response.Content.Headers.ContentLength is long declared && declared > maxBytes)
                throw new UpdateException(UpdateError.InvalidResponse, "GitHub response is too large.");
            await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var memory = new MemoryStream();
            byte[] buffer = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (memory.Length + read > maxBytes)
                    throw new UpdateException(UpdateError.InvalidResponse, "GitHub response is too large.");
                memory.Write(buffer, 0, read);
            }
            return memory.ToArray();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new UpdateException(UpdateError.Cancelled, "Update check was cancelled.");
        }
        catch (UpdateException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new UpdateException(UpdateError.Network, "Could not reach GitHub.", ex);
        }
    }

    private async Task<HttpResponseMessage> SendWithRedirectsAsync(Uri start, string accept, CancellationToken cancellationToken)
    {
        UpdateUrlPolicy.ValidateInitialUri(start, _repository);
        Uri current = start;
        for (int redirect = 0; redirect <= MaxRedirects; redirect++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            request.Headers.UserAgent.ParseAdd("TypeFixer/" + _userAgentVersion);
            request.Headers.Accept.ParseAdd(accept);
            HttpResponseMessage response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!IsRedirect(response.StatusCode))
                return response;

            string? location = response.Headers.Location?.ToString();
            response.Dispose();
            if (redirect == MaxRedirects)
                throw new UpdateException(UpdateError.InvalidResponse, "Too many redirects from GitHub.");
            current = UpdateUrlPolicy.ValidateRedirect(current, location, _repository);
        }
        throw new UpdateException(UpdateError.InvalidResponse, "Too many redirects from GitHub.");
    }

    private static bool IsRedirect(HttpStatusCode code) => code is HttpStatusCode.MovedPermanently or HttpStatusCode.Found
        or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    /// <summary>
    /// Tags the downloaded installer with the Mark-of-the-Web (Zone.Identifier, Internet zone) so
    /// Windows SmartScreen and attachment policies treat it like any other browser download.
    /// </summary>
    private static void MarkOfTheWeb(string path)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n", Encoding.ASCII);
        }
        catch
        {
            // Best effort only; integrity is enforced by the signed-manifest SHA-256 check.
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    public void Dispose() => _http.Dispose();
}
