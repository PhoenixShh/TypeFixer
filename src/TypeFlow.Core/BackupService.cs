using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TypeFlow.Core;

public enum BackupProtection
{
    Password,
    Dpapi
}

public enum BackupError
{
    InvalidFile,
    UnsupportedVersion,
    PasswordRequired,
    WrongPasswordOrCorrupt,
    DpapiUnavailable
}

public sealed class BackupException : Exception
{
    public BackupError Code { get; }
    public BackupException(BackupError code, string message, Exception? inner = null) : base(message, inner) => Code = code;
}

public sealed record BackupData(AppSettings Settings, List<string> Snippets, string AppVersion, DateTimeOffset CreatedUtc);

public sealed class BackupEnvelope
{
    public string Format { get; set; } = BackupService.FormatId;
    public int Version { get; set; } = BackupService.CurrentVersion;
    public string CreatedUtc { get; set; } = string.Empty;
    public string AppVersion { get; set; } = string.Empty;
    public string Protection { get; set; } = "password";
    public string? Kdf { get; set; }
    public int? Iterations { get; set; }
    public string? Salt { get; set; }
    public string? Nonce { get; set; }
    public string? Ciphertext { get; set; }
    public string? Data { get; set; }
}

public sealed class BackupPayload
{
    public AppSettings? Settings { get; set; }
    public List<string>? Snippets { get; set; }
}

/// <summary>
/// Portable encrypted backup format (.tfbak; legacy .lnbak files remain restorable).
/// Password mode uses PBKDF2-SHA256 + AES-256-GCM (cross-machine); DPAPI mode protects with the
/// current Windows user (same-machine only).
/// </summary>
public static class BackupService
{
    public const string FormatId = "typefixer-backup";
    public const string LegacyFormatId = "typefixer-backup";
    public const string OldestFormatId = "typeflow-backup";
    public const int CurrentVersion = 1;
    public const int DefaultIterations = 600_000;

    public static bool IsSupportedFormat(string? format) =>
        string.Equals(format, FormatId, StringComparison.Ordinal) ||
        string.Equals(format, LegacyFormatId, StringComparison.Ordinal) ||
        string.Equals(format, OldestFormatId, StringComparison.Ordinal);
    public const int MinIterations = 100_000;
    public const int MaxIterations = 2_000_000;
    public const int MinPasswordLength = 8;
    public const int MaxFileBytes = 64 * 1024 * 1024;
    public const int MaxPayloadBytes = 32 * 1024 * 1024;
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private static readonly byte[] DpapiEntropy = Encoding.UTF8.GetBytes("TypeFixer.Backup.v1");
    private static readonly byte[][] LegacyDpapiEntropies =
    {
        Encoding.UTF8.GetBytes("TypeFixer.Backup.v1"),
        Encoding.UTF8.GetBytes("TypeFlow.Backup.v1")
    };
    private static readonly JsonSerializerOptions EnvelopeJson = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions PayloadJson = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
        MaxDepth = 32
    };

    public static byte[] Create(
        AppSettings settings,
        IEnumerable<string>? snippets,
        string appVersion,
        BackupProtection protection,
        string? password = null,
        DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (protection == BackupProtection.Password && string.IsNullOrEmpty(password))
            throw new ArgumentException("A password is required.", nameof(password));
        if (protection == BackupProtection.Password && password!.Length < MinPasswordLength)
            throw new ArgumentException($"Password must be at least {MinPasswordLength} characters.", nameof(password));

        DateTimeOffset created = (now ?? DateTimeOffset.UtcNow).ToUniversalTime();
        string createdText = created.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        string versionText = string.IsNullOrWhiteSpace(appVersion) ? "0.0.0" : appVersion.Trim();
        if (versionText.Length > 64) versionText = versionText[..64];

        var payload = new BackupPayload
        {
            Settings = settings,
            Snippets = CleanSnippets(snippets)
        };
        byte[] payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payload, PayloadJson);
        if (payloadBytes.Length > MaxPayloadBytes)
            throw new InvalidOperationException("Backup payload exceeds the maximum supported size.");
        byte[] plain = Compress(payloadBytes);

        var envelope = new BackupEnvelope
        {
            CreatedUtc = createdText,
            AppVersion = versionText,
            Protection = protection == BackupProtection.Password ? "password" : "dpapi"
        };

        if (protection == BackupProtection.Password)
        {
            byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
            byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
            envelope.Kdf = "PBKDF2-SHA256";
            envelope.Iterations = DefaultIterations;
            envelope.Salt = Convert.ToBase64String(salt);
            envelope.Nonce = Convert.ToBase64String(nonce);

            byte[] key = DeriveKey(password!, salt, DefaultIterations);
            byte[] aad = BuildAad(envelope);
            try
            {
                byte[] cipher = new byte[plain.Length];
                byte[] tag = new byte[TagSize];
                using (var aes = new AesGcm(key, TagSize))
                    aes.Encrypt(nonce, plain, cipher, tag, aad);
                envelope.Ciphertext = Convert.ToBase64String(Concat(cipher, tag));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
                CryptographicOperations.ZeroMemory(plain);
            }
        }
        else
        {
            try
            {
                envelope.Data = Convert.ToBase64String(Dpapi.Protect(plain, DpapiEntropy));
            }
            catch (Exception ex) when (ex is not BackupException)
            {
                throw new BackupException(BackupError.DpapiUnavailable, "Windows DPAPI protection is not available.", ex);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }

        byte[] result = JsonSerializer.SerializeToUtf8Bytes(envelope, EnvelopeJson);
        if (result.Length > MaxFileBytes)
            throw new InvalidOperationException("Backup file exceeds the maximum supported size.");
        return result;
    }

    public static void SaveFile(
        string path,
        AppSettings settings,
        IEnumerable<string>? snippets,
        string appVersion,
        BackupProtection protection,
        string? password = null)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A backup path is required.", nameof(path));
        byte[] bytes = Create(settings, snippets, appVersion, protection, password);
        AtomicFile.WriteAllBytes(path, bytes);
    }

    public static BackupData RestoreFile(string path, string? password = null)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A backup path is required.", nameof(path));
        var info = new FileInfo(path);
        if (!info.Exists) throw new BackupException(BackupError.InvalidFile, "Backup file not found.");
        if (info.Length <= 0 || info.Length > MaxFileBytes)
            throw new BackupException(BackupError.InvalidFile, "Backup file size is invalid.");
        byte[] bytes;
        try { bytes = File.ReadAllBytes(path); }
        catch (Exception ex) { throw new BackupException(BackupError.InvalidFile, "Backup file could not be read.", ex); }
        return Restore(bytes, password);
    }

    public static BackupData Restore(byte[] fileBytes, string? password = null)
    {
        if (fileBytes is null || fileBytes.Length == 0 || fileBytes.Length > MaxFileBytes)
            throw new BackupException(BackupError.InvalidFile, "Backup file is empty or too large.");

        BackupEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<BackupEnvelope>(fileBytes, EnvelopeJson);
        }
        catch (Exception ex)
        {
            throw new BackupException(BackupError.InvalidFile, "Backup file is not valid JSON.", ex);
        }
        if (envelope is null || !IsSupportedFormat(envelope.Format))
            throw new BackupException(BackupError.InvalidFile, "Unrecognized backup format.");
        if (envelope.Version != CurrentVersion)
            throw new BackupException(BackupError.UnsupportedVersion, "Unsupported backup format version.");

        byte[] plain;
        if (envelope.Protection == "password")
        {
            if (string.IsNullOrEmpty(password))
                throw new BackupException(BackupError.PasswordRequired, "This backup requires a password.");
            if (envelope.Kdf != "PBKDF2-SHA256" || envelope.Iterations is not int iterations ||
                iterations < MinIterations || iterations > MaxIterations ||
                string.IsNullOrEmpty(envelope.Salt) || string.IsNullOrEmpty(envelope.Nonce) ||
                string.IsNullOrEmpty(envelope.Ciphertext))
                throw new BackupException(BackupError.InvalidFile, "Backup encryption metadata is invalid.");

            byte[] salt, nonce, cipherAndTag;
            try
            {
                salt = Convert.FromBase64String(envelope.Salt);
                nonce = Convert.FromBase64String(envelope.Nonce);
                cipherAndTag = Convert.FromBase64String(envelope.Ciphertext);
            }
            catch (FormatException ex) { throw new BackupException(BackupError.InvalidFile, "Backup data is not valid base64.", ex); }
            if (salt.Length != SaltSize || nonce.Length != NonceSize || cipherAndTag.Length < TagSize)
                throw new BackupException(BackupError.InvalidFile, "Backup encryption parameters are invalid.");

            byte[] cipher = cipherAndTag[..^TagSize];
            byte[] tag = cipherAndTag[^TagSize..];
            byte[] key = DeriveKey(password, salt, iterations);
            byte[] aad = BuildAad(envelope);
            plain = new byte[cipher.Length];
            try
            {
                using var aes = new AesGcm(key, TagSize);
                aes.Decrypt(nonce, cipher, tag, plain, aad);
            }
            catch (CryptographicException ex)
            {
                CryptographicOperations.ZeroMemory(plain);
                throw new BackupException(BackupError.WrongPasswordOrCorrupt, "Wrong password or corrupted backup.", ex);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }
        else if (envelope.Protection == "dpapi")
        {
            if (string.IsNullOrEmpty(envelope.Data))
                throw new BackupException(BackupError.InvalidFile, "Backup data is missing.");
            byte[] blob;
            try { blob = Convert.FromBase64String(envelope.Data); }
            catch (FormatException ex) { throw new BackupException(BackupError.InvalidFile, "Backup data is not valid base64.", ex); }
            try
            {
                plain = Dpapi.Unprotect(blob, DpapiEntropy);
            }
            catch
            {
                byte[]? decrypted = null;
                foreach (byte[] entropy in LegacyDpapiEntropies)
                {
                    try
                    {
                        decrypted = Dpapi.Unprotect(blob, entropy);
                        break;
                    }
                    catch
                    {
                        // Try the next pre-rename entropy.
                    }
                }
                if (decrypted is null)
                    throw new BackupException(BackupError.WrongPasswordOrCorrupt,
                        "Backup cannot be decrypted for this Windows user.");
                plain = decrypted;
            }
        }
        else
        {
            throw new BackupException(BackupError.InvalidFile, "Unknown backup protection type.");
        }

        byte[] payloadBytes;
        try
        {
            payloadBytes = Decompress(plain);
        }
        catch (Exception ex)
        {
            throw new BackupException(BackupError.InvalidFile, "Backup payload is corrupt.", ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }

        BackupPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<BackupPayload>(payloadBytes, PayloadJson);
        }
        catch (Exception ex)
        {
            throw new BackupException(BackupError.InvalidFile, "Backup payload is invalid.", ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payloadBytes);
        }
        if (payload?.Settings is null)
            throw new BackupException(BackupError.InvalidFile, "Backup does not contain settings.");

        DateTimeOffset created = DateTimeOffset.TryParse(envelope.CreatedUtc, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind, out DateTimeOffset parsed)
            ? parsed
            : DateTimeOffset.MinValue;
        var settings = SettingsStore.Normalize(payload.Settings);
        var snippets = CleanSnippets(payload.Snippets);
        string appVersion = string.IsNullOrWhiteSpace(envelope.AppVersion) ? "0.0.0" : envelope.AppVersion.Trim();
        return new BackupData(settings, snippets, appVersion, created);
    }

    private static List<string> CleanSnippets(IEnumerable<string>? snippets)
    {
        var clean = new List<string>();
        if (snippets is null) return clean;
        foreach (string item in snippets)
        {
            if (string.IsNullOrWhiteSpace(item)) continue;
            string oneLine = SnippetStore.Collapse(item);
            if (oneLine.Length > SnippetStore.MaxTextLength) oneLine = oneLine[..SnippetStore.MaxTextLength];
            clean.Add(oneLine);
            if (clean.Count >= SnippetStore.MaxItems) break;
        }
        return clean;
    }

    private static byte[] DeriveKey(string password, byte[] salt, int iterations)
    {
        byte[] passwordBytes = Encoding.UTF8.GetBytes(password);
        try
        {
            return Rfc2898DeriveBytes.Pbkdf2(passwordBytes, salt, iterations, HashAlgorithmName.SHA256, 32);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }

    private static byte[] BuildAad(BackupEnvelope envelope) =>
        Encoding.UTF8.GetBytes(string.Join("\n",
            string.IsNullOrEmpty(envelope.Format) ? FormatId : envelope.Format,
            envelope.Version.ToString(System.Globalization.CultureInfo.InvariantCulture),
            envelope.CreatedUtc ?? string.Empty,
            envelope.AppVersion ?? string.Empty,
            envelope.Protection ?? string.Empty,
            envelope.Kdf ?? string.Empty,
            (envelope.Iterations ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture),
            envelope.Salt ?? string.Empty,
            envelope.Nonce ?? string.Empty));

    private static byte[] Compress(byte[] data)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
            gzip.Write(data, 0, data.Length);
        return output.ToArray();
    }

    private static byte[] Decompress(byte[] compressed)
    {
        using var input = new MemoryStream(compressed, writable: false);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        byte[] buffer = new byte[81920];
        int read;
        while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (output.Length + read > MaxPayloadBytes)
                throw new InvalidDataException("Backup payload exceeds the size limit.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private static byte[] Concat(byte[] a, byte[] b)
    {
        var result = new byte[a.Length + b.Length];
        Buffer.BlockCopy(a, 0, result, 0, a.Length);
        Buffer.BlockCopy(b, 0, result, a.Length, b.Length);
        return result;
    }

    private static class Dpapi
    {
        private const int CryptProtectUiForbidden = 0x1;

        [StructLayout(LayoutKind.Sequential)]
        private struct DataBlob
        {
            public int Size;
            public IntPtr Data;
        }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptProtectData(ref DataBlob dataIn, string? description, ref DataBlob entropy,
            IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptUnprotectData(ref DataBlob dataIn, IntPtr description, ref DataBlob entropy,
            IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);

        public static byte[] Protect(byte[] data, byte[] entropy)
        {
            EnsureWindows();
            return Transform(data, entropy, protect: true);
        }

        public static byte[] Unprotect(byte[] data, byte[] entropy)
        {
            EnsureWindows();
            return Transform(data, entropy, protect: false);
        }

        private static void EnsureWindows()
        {
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException("DPAPI is only available on Windows.");
        }

        private static byte[] Transform(byte[] data, byte[] entropy, bool protect)
        {
            IntPtr dataPtr = Marshal.AllocHGlobal(data.Length);
            IntPtr entropyPtr = Marshal.AllocHGlobal(entropy.Length);
            DataBlob output = default;
            try
            {
                Marshal.Copy(data, 0, dataPtr, data.Length);
                Marshal.Copy(entropy, 0, entropyPtr, entropy.Length);
                var input = new DataBlob { Size = data.Length, Data = dataPtr };
                var entropyBlob = new DataBlob { Size = entropy.Length, Data = entropyPtr };
                bool ok = protect
                    ? CryptProtectData(ref input, "TypeFixer Backup", ref entropyBlob, IntPtr.Zero, IntPtr.Zero,
                        CryptProtectUiForbidden, out output)
                    : CryptUnprotectData(ref input, IntPtr.Zero, ref entropyBlob, IntPtr.Zero, IntPtr.Zero,
                        CryptProtectUiForbidden, out output);
                if (!ok)
                    throw new CryptographicException(Marshal.GetLastWin32Error());
                byte[] result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                return result;
            }
            finally
            {
                if (output.Data != IntPtr.Zero)
                {
                    ZeroNative(output.Data, output.Size);
                    LocalFree(output.Data);
                }
                ZeroNative(dataPtr, data.Length);
                ZeroNative(entropyPtr, entropy.Length);
                Marshal.FreeHGlobal(dataPtr);
                Marshal.FreeHGlobal(entropyPtr);
            }
        }

        private static void ZeroNative(IntPtr pointer, int length)
        {
            if (pointer == IntPtr.Zero || length <= 0) return;
            Marshal.Copy(new byte[length], 0, pointer, length);
        }
    }
}
