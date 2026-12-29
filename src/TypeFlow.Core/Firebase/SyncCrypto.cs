using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TypeFlow.Core;

public sealed record SealedPayload(byte[] Nonce, byte[] Ciphertext, int ChunkCount);

/// <summary>
/// End-to-end encryption for synced data (PBKDF2-SHA256 + AES-256-GCM + GZip). The passphrase
/// never leaves the device; the derived key is only cached locally with DPAPI.
/// </summary>
public static class SyncCrypto
{
    public const string FormatId = "typefixer-sync";
    public const int Version = 1;
    public const string KdfName = "PBKDF2-SHA256";
    public const int DefaultIterations = 600_000;
    public const int MinIterations = 100_000;
    public const int MaxIterations = 2_000_000;
    public const int SaltSize = 16;
    public const int NonceSize = 12;
    public const int TagSize = 16;
    public const int KeySize = 32;
    public const int MinPassphraseLength = 8;
    public const int MaxPassphraseLength = 256;
    public const int ChunkSize = 650 * 1024;
    public const int MaxCiphertextBytes = 5 * 1024 * 1024;
    public const int MaxPlainBytes = 16 * 1024 * 1024;

    public static byte[] CreateSalt() => RandomNumberGenerator.GetBytes(SaltSize);

    public static void ValidatePassphrase(string? passphrase)
    {
        if (string.IsNullOrEmpty(passphrase) || passphrase.Length < MinPassphraseLength)
            throw new SyncException(SyncError.InvalidPassphrase, "Sync passphrase must be at least 8 characters.");
        if (passphrase.Length > MaxPassphraseLength)
            throw new SyncException(SyncError.InvalidPassphrase, "Sync passphrase is too long.");
    }

    public static byte[] DeriveKey(string passphrase, byte[] salt, int iterations)
    {
        ValidatePassphrase(passphrase);
        if (salt is null || salt.Length != SaltSize) throw new ArgumentException("Invalid salt.", nameof(salt));
        if (iterations < MinIterations || iterations > MaxIterations) throw new ArgumentException("Invalid iteration count.", nameof(iterations));
        byte[] passwordBytes = Encoding.UTF8.GetBytes(passphrase);
        try
        {
            return Rfc2898DeriveBytes.Pbkdf2(passwordBytes, salt, iterations, HashAlgorithmName.SHA256, KeySize);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }

    public static SealedPayload Seal(SyncPayload payload, byte[] key, string uid, int revision, byte[] salt, int iterations)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ValidateKey(key);
        ValidateContext(uid, revision, salt, iterations);
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(payload, SyncJson.Options);
        try
        {
            if (json.Length > MaxPlainBytes) throw new SyncException(SyncError.PayloadTooLarge, "Sync payload is too large.");
            byte[] compressed = Compress(json);
            int chunkCount = compressed.Length + TagSize > ChunkSize
                ? (compressed.Length + TagSize + ChunkSize - 1) / ChunkSize
                : 0;
            int cipherLength = compressed.Length + TagSize;
            if (cipherLength > MaxCiphertextBytes || chunkCount > 16)
                throw new SyncException(SyncError.PayloadTooLarge, "Sync payload exceeds the cloud size limit.");
            byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
            byte[] cipher = new byte[compressed.Length];
            byte[] tag = new byte[TagSize];
            byte[] aad = BuildAad(uid, revision, chunkCount, salt);
            try
            {
                using (var aes = new AesGcm(key, TagSize))
                    aes.Encrypt(nonce, compressed, cipher, tag, aad);
                return new SealedPayload(nonce, Concat(cipher, tag), chunkCount);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(compressed);
                CryptographicOperations.ZeroMemory(aad);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(json);
        }
    }

    public static SyncPayload Unseal(
        byte[] ciphertextAndTag,
        byte[] nonce,
        byte[] key,
        string uid,
        int revision,
        int chunkCount,
        byte[] salt,
        int iterations)
    {
        ValidateKey(key);
        ValidateContext(uid, revision, salt, iterations);
        if (nonce is null || nonce.Length != NonceSize) throw new SyncException(SyncError.CorruptData, "Sync nonce is invalid.");
        if (chunkCount is < 0 or > 16) throw new SyncException(SyncError.CorruptData, "Sync chunk count is invalid.");
        if (ciphertextAndTag is null || ciphertextAndTag.Length < TagSize + 1 || ciphertextAndTag.Length > MaxCiphertextBytes)
            throw new SyncException(SyncError.CorruptData, "Sync ciphertext is invalid.");
        byte[] cipher = ciphertextAndTag[..^TagSize];
        byte[] tag = ciphertextAndTag[^TagSize..];
        byte[] compressed = new byte[cipher.Length];
        byte[] aad = BuildAad(uid, revision, chunkCount, salt);
        try
        {
            try
            {
                using var aes = new AesGcm(key, TagSize);
                aes.Decrypt(nonce, cipher, tag, compressed, aad);
            }
            catch (CryptographicException ex)
            {
                throw new SyncException(SyncError.InvalidPassphrase, "Wrong sync passphrase or corrupted cloud data.", ex);
            }
            byte[] json = Decompress(compressed);
            try
            {
                SyncPayload? payload = JsonSerializer.Deserialize<SyncPayload>(json, SyncJson.Options);
                if (payload is null) throw new SyncException(SyncError.CorruptData, "Sync payload is empty.");
                payload.Settings ??= new SyncableSettings();
                payload.Snippets ??= new List<string>();
                return payload;
            }
            catch (JsonException ex)
            {
                throw new SyncException(SyncError.CorruptData, "Sync payload is invalid.", ex);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(json);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(compressed);
            CryptographicOperations.ZeroMemory(aad);
        }
    }

    public static byte[] BuildAad(string uid, int revision, int chunkCount, byte[] salt)
    {
        ValidateContext(uid, revision, salt, DefaultIterations);
        string saltText = Convert.ToBase64String(salt);
        return Encoding.UTF8.GetBytes(string.Join("\n", FormatId, Version, uid, revision, chunkCount, saltText));
    }

    public static IReadOnlyList<byte[]> Split(byte[] data, int chunkSize = ChunkSize)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (chunkSize < 1024 || chunkSize > 900 * 1024) throw new ArgumentException("Invalid chunk size.", nameof(chunkSize));
        if (data.Length == 0) return new[] { Array.Empty<byte>() };
        var chunks = new List<byte[]>((data.Length + chunkSize - 1) / chunkSize);
        for (int offset = 0; offset < data.Length; offset += chunkSize)
        {
            int length = Math.Min(chunkSize, data.Length - offset);
            byte[] chunk = new byte[length];
            Buffer.BlockCopy(data, offset, chunk, 0, length);
            chunks.Add(chunk);
        }
        return chunks;
    }

    public static byte[] Join(IReadOnlyList<byte[]> chunks, int maxBytes = MaxCiphertextBytes)
    {
        if (chunks is null || chunks.Count == 0) throw new SyncException(SyncError.CorruptData, "Sync chunks are missing.");
        int total = 0;
        foreach (byte[] chunk in chunks)
        {
            if (chunk is null) throw new SyncException(SyncError.CorruptData, "Sync chunk is missing.");
            total += chunk.Length;
            if (total > maxBytes) throw new SyncException(SyncError.CorruptData, "Sync data is too large.");
        }
        byte[] result = new byte[total];
        int offset = 0;
        foreach (byte[] chunk in chunks)
        {
            Buffer.BlockCopy(chunk, 0, result, offset, chunk.Length);
            offset += chunk.Length;
        }
        return result;
    }

    private static void ValidateKey(byte[] key)
    {
        if (key is null || key.Length != KeySize) throw new ArgumentException("Invalid sync key.", nameof(key));
    }

    private static void ValidateContext(string uid, int revision, byte[] salt, int iterations)
    {
        if (string.IsNullOrWhiteSpace(uid) || uid.Length > 128) throw new ArgumentException("Invalid user id.", nameof(uid));
        if (revision < 1) throw new ArgumentException("Invalid revision.", nameof(revision));
        if (salt is null || salt.Length != SaltSize) throw new ArgumentException("Invalid salt.", nameof(salt));
        if (iterations < MinIterations || iterations > MaxIterations) throw new ArgumentException("Invalid iteration count.", nameof(iterations));
    }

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
            if (output.Length + read > MaxPlainBytes)
                throw new SyncException(SyncError.PayloadTooLarge, "Sync payload is too large.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private static byte[] Concat(byte[] a, byte[] b)
    {
        byte[] result = new byte[a.Length + b.Length];
        Buffer.BlockCopy(a, 0, result, 0, a.Length);
        Buffer.BlockCopy(b, 0, result, a.Length, b.Length);
        return result;
    }
}
