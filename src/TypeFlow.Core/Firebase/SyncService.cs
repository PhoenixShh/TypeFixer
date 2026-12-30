using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TypeFlow.Core;

public enum SyncOutcomeKind
{
    UpToDate,
    Pulled,
    Pushed,
    Merged
}

public enum SyncInitialPolicy
{
    Merge,
    ApplyRemote,
    PushLocal,
    /// <summary>Overwrite the cloud copy with this device's data using a new key (fresh device, cloud unreadable).</summary>
    ReplaceRemote
}

public sealed record SyncOutcome(SyncOutcomeKind Kind, int Revision, bool AppliedRemote, bool Pushed, bool StateSaved = true);

public sealed record SyncRemoteInfo(bool Exists, int Revision, bool HasLocalBase, bool HasCachedKey, bool LocalHasData);

/// <summary>
/// Orchestrates E2E encrypted sync against Firestore. Transport and auth are injected so the
/// service can be tested with a fake HttpMessageHandler and temporary data files.
/// </summary>
public sealed class SyncService
{
    private const string StateFileName = "sync-state.bin";
    private const string StateScope = "SyncState";
    private const int MaxStateBytes = 24 * 1024 * 1024;

    private readonly FirebaseClientConfig _config;
    private readonly FirestoreRestClient _firestore;
    private readonly Func<bool, CancellationToken, Task<FirebaseSession?>> _authorize;
    private readonly Func<SyncPayload> _captureLocal;
    private readonly Func<SyncPayload, bool> _applyLocal;
    private readonly string _statePath;
    private readonly string _deviceId;
    private readonly int _iterations;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private SyncLocalState? _state;
    private CancellationToken _activeToken = CancellationToken.None;
    private int _clearPending;
    private bool _lastStateSaved = true;

    public SyncService(
        FirebaseClientConfig config,
        FirestoreRestClient firestore,
        Func<bool, CancellationToken, Task<FirebaseSession?>> authorize,
        Func<SyncPayload> captureLocal,
        Func<SyncPayload, bool> applyLocal,
        string? statePath = null,
        string? deviceId = null,
        int iterations = SyncCrypto.DefaultIterations)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _firestore = firestore ?? throw new ArgumentNullException(nameof(firestore));
        _authorize = authorize ?? throw new ArgumentNullException(nameof(authorize));
        _captureLocal = captureLocal ?? throw new ArgumentNullException(nameof(captureLocal));
        _applyLocal = applyLocal ?? throw new ArgumentNullException(nameof(applyLocal));
        _statePath = statePath ?? Path.Combine(AppPaths.DataDirectory, StateFileName);
        _deviceId = string.IsNullOrWhiteSpace(deviceId) ? "device" : deviceId.Trim();
        if (iterations < SyncCrypto.MinIterations || iterations > SyncCrypto.MaxIterations)
            throw new ArgumentOutOfRangeException(nameof(iterations));
        _iterations = iterations;
    }

    public string DeviceId => _deviceId;

    public async Task<SyncRemoteInfo> InspectAsync(CancellationToken cancellationToken = default)
    {
        EnsureConfigured();
        FirebaseSession session = await RequireSessionAsync(false, cancellationToken).ConfigureAwait(false);
        SyncLocalState? state = LoadState();
        bool sameUser = state is not null && state.Uid == session.Uid;
        FirestoreDocument? manifest;
        try
        {
            manifest = await _firestore.GetDocumentAsync(ManifestPath(session.Uid), session.IdToken, cancellationToken).ConfigureAwait(false);
        }
        catch (FirebaseApiException ex)
        {
            throw MapApiException(ex);
        }
        int revision = 0;
        bool keyMatchesRemote = true;
        if (manifest is not null)
        {
            try
            {
                SyncEnvelope parsed = ParseEnvelope(manifest);
                revision = parsed.Revision;
                // A cached key that was derived for another salt (passphrase changed on another
                // device, or cloud data replaced) cannot open this copy; report it as missing.
                keyMatchesRemote = state is not null && state.Salt == parsed.Salt && state.Iterations == parsed.Iterations;
            }
            catch (SyncException)
            {
                revision = 0;
                keyMatchesRemote = false;
            }
        }
        SyncPayload local = _captureLocal();
        return new SyncRemoteInfo(
            manifest is not null,
            revision,
            sameUser && state!.BasePayload is not null,
            sameUser && state!.CachedKey is { Length: SyncCrypto.KeySize } && keyMatchesRemote,
            local.Snippets.Count > 0 || !SyncMerge.SettingsEqual(local.Settings, new SyncableSettings()));
    }

    public async Task<SyncOutcome> SyncAsync(
        string? passphrase,
        SyncInitialPolicy policy = SyncInitialPolicy.Merge,
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();
        if (!string.IsNullOrEmpty(passphrase)) SyncCrypto.ValidatePassphrase(passphrase);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            bool forceRefresh = false;
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    SyncOutcome outcome = await SyncCoreAsync(passphrase, policy, forceRefresh, cancellationToken).ConfigureAwait(false);
                    return outcome with { StateSaved = _lastStateSaved };
                }
                catch (FirebaseApiException ex) when (ex.StatusCode == 401 && attempt == 0)
                {
                    forceRefresh = true;
                }
                catch (FirebaseApiException ex)
                {
                    throw MapApiException(ex);
                }
            }
        }
        finally
        {
            _activeToken = CancellationToken.None;
            if (Interlocked.Exchange(ref _clearPending, 0) != 0) ClearLocalState();
            _gate.Release();
        }
    }

    public async Task<SyncOutcome> ChangePassphraseAsync(string oldPassphrase, string newPassphrase, CancellationToken cancellationToken = default)
    {
        EnsureConfigured();
        SyncCrypto.ValidatePassphrase(oldPassphrase);
        SyncCrypto.ValidatePassphrase(newPassphrase);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            bool forceRefresh = false;
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    SyncOutcome outcome = await ChangePassphraseCoreAsync(oldPassphrase, newPassphrase, forceRefresh, cancellationToken).ConfigureAwait(false);
                    return outcome with { StateSaved = _lastStateSaved };
                }
                catch (FirebaseApiException ex) when (ex.StatusCode == 401 && attempt == 0)
                {
                    forceRefresh = true;
                }
                catch (FirebaseApiException ex)
                {
                    throw MapApiException(ex);
                }
            }
        }
        finally
        {
            _activeToken = CancellationToken.None;
            if (Interlocked.Exchange(ref _clearPending, 0) != 0) ClearLocalState();
            _gate.Release();
        }
    }

    public void ClearLocalState()
    {
        _state = null;
        try { if (File.Exists(_statePath)) File.Delete(_statePath); } catch { }
    }

    /// <summary>
    /// Deletes the cached sync state synchronously when the sync gate is free, so sign-out and
    /// forget finish before the app can exit (no fire-and-forget delete).
    /// </summary>
    public bool TryClearLocalState(int timeoutMs = 1000)
    {
        // Leave _activeToken alone so an in-flight sync stays cancellable and cannot write the old
        // user's state after a sign-out; if the gate is busy, clear as soon as the sync releases it.
        if (_gate.Wait(Math.Max(0, timeoutMs)))
        {
            try
            {
                ClearLocalState();
                return true;
            }
            finally
            {
                _gate.Release();
            }
        }
        Interlocked.Exchange(ref _clearPending, 1);
        return false;
    }

    public async Task ClearLocalStateAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try { ClearLocalState(); }
        finally { _gate.Release(); }
    }

    private async Task<SyncOutcome> SyncCoreAsync(string? passphrase, SyncInitialPolicy policy, bool forceRefresh, CancellationToken cancellationToken)
    {
        _activeToken = cancellationToken;
        _lastStateSaved = true;
        FirebaseSession session = await RequireSessionAsync(forceRefresh, cancellationToken).ConfigureAwait(false);
        SyncLocalState? state = LoadState();
        if (state is not null && state.Uid != session.Uid) state = null;
        FirestoreDocument? manifest;
        try
        {
            manifest = await _firestore.GetDocumentAsync(ManifestPath(session.Uid), session.IdToken, cancellationToken).ConfigureAwait(false);
        }
        catch (FirebaseApiException ex) when (ex.StatusCode != 401)
        {
            throw MapApiException(ex);
        }
        SyncPayload local = NormalizePayload(_captureLocal());

        if (manifest is null)
        {
            // No cloud document yet: create it from this device.
            byte[] initialSalt;
            byte[] initialKey;
            int initialIterations = _iterations;
            if (!string.IsNullOrEmpty(passphrase))
            {
                initialSalt = state?.SaltBytes is { Length: SyncCrypto.SaltSize } existing && state.CachedKey is { Length: SyncCrypto.KeySize }
                    ? existing
                    : SyncCrypto.CreateSalt();
                initialKey = SyncCrypto.DeriveKey(passphrase, initialSalt, initialIterations);
            }
            else if (state?.CachedKey is { Length: SyncCrypto.KeySize } cached && state.SaltBytes is { Length: SyncCrypto.SaltSize } cachedSalt)
            {
                initialSalt = cachedSalt;
                initialKey = cached.ToArray();
                initialIterations = state.Iterations;
            }
            else
            {
                throw new SyncException(SyncError.PassphraseRequired, "A sync passphrase is required to create cloud data.");
            }
            try
            {
                (SyncPayload pushed, int newRevision) = await PushAsync(session, null, null, local, initialKey, initialSalt, initialIterations, 1, cancellationToken).ConfigureAwait(false);
                SaveState(new SyncLocalState
                {
                    Uid = session.Uid,
                    Revision = newRevision,
                    Salt = Convert.ToBase64String(initialSalt),
                    Iterations = initialIterations,
                    CachedKey = initialKey.ToArray(),
                    BasePayload = pushed
                });
                return new SyncOutcome(SyncOutcomeKind.Pushed, newRevision, false, true);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(initialKey);
            }
        }

        if (policy == SyncInitialPolicy.ReplaceRemote)
        {
            // Overwriting the cloud copy must not depend on being able to read the old one.
            SyncEnvelope? oldEnvelope = null;
            try { oldEnvelope = ParseEnvelope(manifest); } catch (SyncException) { }
            if (oldEnvelope is null)
            {
                // Unparseable manifest (corrupt or foreign format): use the raw metadata so the new
                // revision cannot collide with existing chunk documents and they get cleaned up.
                long rawRevision = FirestoreValues.Long(manifest.Fields, "revision");
                long rawChunks = FirestoreValues.Long(manifest.Fields, "chunkCount");
                oldEnvelope = new SyncEnvelope
                {
                    Revision = (int)Math.Clamp(rawRevision, 0, 1_000_000),
                    ChunkCount = (int)Math.Clamp(rawChunks, 0, 16)
                };
            }
            return await ReplaceRemoteAsync(session, manifest, oldEnvelope, local, state, passphrase, cancellationToken).ConfigureAwait(false);
        }

        SyncEnvelope envelope = ParseEnvelope(manifest);
        if (state is not null && state.Uid == session.Uid &&
            string.Equals(state.Salt, envelope.Salt, StringComparison.Ordinal) && state.Iterations == envelope.Iterations &&
            envelope.Revision < state.Revision)
        {
            // An older revision than this device's last sync is a rollback (stale or replayed cloud
            // copy); never apply it over newer state. Replacing the cloud copy stays an explicit action.
            throw new SyncException(SyncError.RollbackDetected, "Cloud data is older than this device's last sync; refusing to apply it.");
        }
        byte[] serverSalt = DecodeBase64(envelope.Salt, SyncCrypto.SaltSize, "salt");
        (byte[] key, SyncPayload remote) = await DecryptWithKeyAsync(session, envelope, manifest, serverSalt, passphrase, state, cancellationToken).ConfigureAwait(false);
        try
        {
            remote = NormalizePayload(remote);
            SyncPayload? basePayload = state?.BasePayload is null ? null : NormalizePayload(state.BasePayload);

            if (basePayload is null)
            {
                // Keep the derived key right after the first successful decrypt so a later push
                // failure does not ask for the passphrase again; the base stays empty so the next
                // attempt merges the same two payloads again.
                SaveState(new SyncLocalState
                {
                    Uid = session.Uid, Revision = envelope.Revision, Salt = Convert.ToBase64String(serverSalt),
                    Iterations = envelope.Iterations, CachedKey = key.ToArray(), BasePayload = null
                });
                // First sync of this device against existing cloud data.
                switch (policy)
                {
                    case SyncInitialPolicy.ApplyRemote:
                    {
                        if (!_applyLocal(remote)) throw new SyncException(SyncError.ApplyFailed, "Could not apply cloud data.");
                        SaveState(new SyncLocalState
                        {
                            Uid = session.Uid, Revision = envelope.Revision, Salt = Convert.ToBase64String(serverSalt),
                            Iterations = envelope.Iterations, CachedKey = key.ToArray(), BasePayload = remote
                        });
                        return new SyncOutcome(SyncOutcomeKind.Pulled, envelope.Revision, true, false);
                    }
                    case SyncInitialPolicy.PushLocal:
                    {
                        (SyncPayload pushed, int newRevision) = await PushAsync(session, manifest, envelope, local, key, serverSalt, envelope.Iterations, envelope.Revision + 1, cancellationToken).ConfigureAwait(false);
                        SaveState(new SyncLocalState
                        {
                            Uid = session.Uid, Revision = newRevision, Salt = Convert.ToBase64String(serverSalt),
                            Iterations = envelope.Iterations, CachedKey = key.ToArray(), BasePayload = pushed
                        });
                        return new SyncOutcome(SyncOutcomeKind.Pushed, newRevision, false, true);
                    }
                    default:
                    {
                        SyncPayload merged = SyncMerge.MergeInitial(local, remote);
                        if (!_applyLocal(merged)) throw new SyncException(SyncError.ApplyFailed, "Could not apply merged data.");
                        if (!SyncMerge.PayloadEquals(merged, remote))
                        {
                            (SyncPayload pushed, int newRevision) = await PushAsync(session, manifest, envelope, merged, key, serverSalt, envelope.Iterations, envelope.Revision + 1, cancellationToken).ConfigureAwait(false);
                            SaveState(new SyncLocalState
                            {
                                Uid = session.Uid, Revision = newRevision, Salt = Convert.ToBase64String(serverSalt),
                                Iterations = envelope.Iterations, CachedKey = key.ToArray(), BasePayload = pushed
                            });
                            return new SyncOutcome(SyncOutcomeKind.Merged, newRevision, true, true);
                        }
                        SaveState(new SyncLocalState
                        {
                            Uid = session.Uid, Revision = envelope.Revision, Salt = Convert.ToBase64String(serverSalt),
                            Iterations = envelope.Iterations, CachedKey = key.ToArray(), BasePayload = remote
                        });
                        return new SyncOutcome(SyncOutcomeKind.Merged, envelope.Revision, true, false);
                    }
                }
            }

            bool localChanged = !SyncMerge.PayloadEquals(basePayload, local);
            bool remoteChanged = !SyncMerge.PayloadEquals(basePayload, remote) || state!.Revision != envelope.Revision;
            if (!localChanged && !remoteChanged)
            {
                return new SyncOutcome(SyncOutcomeKind.UpToDate, envelope.Revision, false, false);
            }
            if (!localChanged && remoteChanged)
            {
                if (!_applyLocal(remote)) throw new SyncException(SyncError.ApplyFailed, "Could not apply cloud data.");
                SaveState(new SyncLocalState
                {
                    Uid = session.Uid, Revision = envelope.Revision, Salt = Convert.ToBase64String(serverSalt),
                    Iterations = envelope.Iterations, CachedKey = key.ToArray(), BasePayload = remote
                });
                return new SyncOutcome(SyncOutcomeKind.Pulled, envelope.Revision, true, false);
            }
            if (localChanged && !remoteChanged)
            {
                if (SyncMerge.PayloadEquals(local, remote))
                {
                    SaveState(new SyncLocalState
                    {
                        Uid = session.Uid, Revision = envelope.Revision, Salt = Convert.ToBase64String(serverSalt),
                        Iterations = envelope.Iterations, CachedKey = key.ToArray(), BasePayload = remote
                    });
                    return new SyncOutcome(SyncOutcomeKind.UpToDate, envelope.Revision, false, false);
                }
                (SyncPayload pushed, int newRevision) = await PushAsync(session, manifest, envelope, local, key, serverSalt, envelope.Iterations, envelope.Revision + 1, cancellationToken).ConfigureAwait(false);
                SaveState(new SyncLocalState
                {
                    Uid = session.Uid, Revision = newRevision, Salt = Convert.ToBase64String(serverSalt),
                    Iterations = envelope.Iterations, CachedKey = key.ToArray(), BasePayload = pushed
                });
                return new SyncOutcome(SyncOutcomeKind.Pushed, newRevision, false, true);
            }

            // Both sides changed: three-way merge (local wins per-field conflicts, snippets are merged).
            SyncPayload mergedPayload = SyncMerge.Merge(basePayload, local, remote);
            bool applyMerged = !SyncMerge.PayloadEquals(mergedPayload, local);
            if (applyMerged && !_applyLocal(mergedPayload)) throw new SyncException(SyncError.ApplyFailed, "Could not apply merged data.");
            if (!SyncMerge.PayloadEquals(mergedPayload, remote))
            {
                (SyncPayload pushed, int newRevision) = await PushAsync(session, manifest, envelope, mergedPayload, key, serverSalt, envelope.Iterations, envelope.Revision + 1, cancellationToken).ConfigureAwait(false);
                SaveState(new SyncLocalState
                {
                    Uid = session.Uid, Revision = newRevision, Salt = Convert.ToBase64String(serverSalt),
                    Iterations = envelope.Iterations, CachedKey = key.ToArray(), BasePayload = pushed
                });
                return new SyncOutcome(SyncOutcomeKind.Merged, newRevision, applyMerged, true);
            }
            SaveState(new SyncLocalState
            {
                Uid = session.Uid, Revision = envelope.Revision, Salt = Convert.ToBase64String(serverSalt),
                Iterations = envelope.Iterations, CachedKey = key.ToArray(), BasePayload = remote
            });
            return new SyncOutcome(SyncOutcomeKind.Merged, envelope.Revision, applyMerged, false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>
    /// Replaces the cloud copy with this device's data under a new salt/key. Used when the local
    /// device is fresh and the existing cloud data cannot be opened (forgotten passphrase).
    /// </summary>
    private async Task<SyncOutcome> ReplaceRemoteAsync(
        FirebaseSession session,
        FirestoreDocument manifest,
        SyncEnvelope? oldEnvelope,
        SyncPayload local,
        SyncLocalState? state,
        string? passphrase,
        CancellationToken cancellationToken)
    {
        byte[] salt;
        byte[] key;
        int iterations = _iterations;
        if (!string.IsNullOrEmpty(passphrase))
        {
            salt = SyncCrypto.CreateSalt();
            key = SyncCrypto.DeriveKey(passphrase, salt, iterations);
        }
        else if (state?.CachedKey is { Length: SyncCrypto.KeySize } cached && state.SaltBytes is { Length: SyncCrypto.SaltSize } cachedSalt)
        {
            salt = cachedSalt;
            key = cached.ToArray();
            iterations = state.Iterations;
        }
        else
        {
            throw new SyncException(SyncError.PassphraseRequired, "A sync passphrase is required to replace cloud data.");
        }
        try
        {
            int baseRevision = oldEnvelope?.Revision ?? 0;
            (SyncPayload pushed, int newRevision) = await PushAsync(session, manifest, oldEnvelope ?? new SyncEnvelope(), local,
                key, salt, iterations, baseRevision + 1, cancellationToken).ConfigureAwait(false);
            SaveState(new SyncLocalState
            {
                Uid = session.Uid, Revision = newRevision, Salt = Convert.ToBase64String(salt),
                Iterations = iterations, CachedKey = key.ToArray(), BasePayload = pushed
            });
            return new SyncOutcome(SyncOutcomeKind.Pushed, newRevision, false, true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private async Task<SyncOutcome> ChangePassphraseCoreAsync(string oldPassphrase, string newPassphrase, bool forceRefresh, CancellationToken cancellationToken)
    {
        _activeToken = cancellationToken;
        _lastStateSaved = true;
        FirebaseSession session = await RequireSessionAsync(forceRefresh, cancellationToken).ConfigureAwait(false);
        SyncLocalState? state = LoadState();
        if (state is not null && state.Uid != session.Uid) state = null;
        FirestoreDocument? manifest;
        try
        {
            manifest = await _firestore.GetDocumentAsync(ManifestPath(session.Uid), session.IdToken, cancellationToken).ConfigureAwait(false);
        }
        catch (FirebaseApiException ex) when (ex.StatusCode != 401)
        {
            throw MapApiException(ex);
        }
        if (manifest is null)
        {
            byte[] newSaltOnly = SyncCrypto.CreateSalt();
            byte[] newKeyOnly = SyncCrypto.DeriveKey(newPassphrase, newSaltOnly, _iterations);
            SaveState(new SyncLocalState
            {
                Uid = session.Uid, Revision = 0, Salt = Convert.ToBase64String(newSaltOnly),
                Iterations = _iterations, CachedKey = newKeyOnly, BasePayload = null
            });
            CryptographicOperations.ZeroMemory(newKeyOnly);
            return new SyncOutcome(SyncOutcomeKind.UpToDate, 0, false, false);
        }
        SyncEnvelope envelope = ParseEnvelope(manifest);
        byte[] oldSalt = DecodeBase64(envelope.Salt, SyncCrypto.SaltSize, "salt");
        (byte[] oldKey, SyncPayload remote) = await DecryptWithKeyAsync(session, envelope, manifest, oldSalt, oldPassphrase, null, cancellationToken).ConfigureAwait(false);
        try
        {
            SyncPayload local = NormalizePayload(_captureLocal());
            SyncPayload? basePayload = state?.BasePayload is null ? null : NormalizePayload(state.BasePayload);
            SyncPayload merged = basePayload is null
                ? SyncMerge.MergeInitial(local, remote)
                : SyncMerge.Merge(basePayload, local, remote);
            byte[] newSalt = SyncCrypto.CreateSalt();
            byte[] newKey = SyncCrypto.DeriveKey(newPassphrase, newSalt, _iterations);
            try
            {
                bool applied = !SyncMerge.PayloadEquals(merged, local);
                if (applied && !_applyLocal(merged)) throw new SyncException(SyncError.ApplyFailed, "Could not apply merged data.");
                (SyncPayload pushed, int newRevision) = await PushAsync(session, manifest, envelope, merged, newKey, newSalt,
                    _iterations, envelope.Revision + 1, cancellationToken).ConfigureAwait(false);
                SaveState(new SyncLocalState
                {
                    Uid = session.Uid, Revision = newRevision, Salt = Convert.ToBase64String(newSalt),
                    Iterations = _iterations, CachedKey = newKey.ToArray(), BasePayload = pushed
                });
                return new SyncOutcome(SyncOutcomeKind.Merged, newRevision, applied, true);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(newKey);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(oldKey);
        }
    }

    private async Task<(byte[] Key, SyncPayload Payload)> DecryptWithKeyAsync(
        FirebaseSession session,
        SyncEnvelope envelope,
        FirestoreDocument manifest,
        byte[] salt,
        string? passphrase,
        SyncLocalState? state,
        CancellationToken cancellationToken)
    {
        byte[] key;
        if (!string.IsNullOrEmpty(passphrase))
        {
            key = SyncCrypto.DeriveKey(passphrase, salt, envelope.Iterations);
        }
        else if (state?.CachedKey is { Length: SyncCrypto.KeySize } cached &&
                 state.Uid == session.Uid && state.Salt == envelope.Salt && state.Iterations == envelope.Iterations)
        {
            key = cached.ToArray();
        }
        else
        {
            throw new SyncException(SyncError.PassphraseRequired, "The sync passphrase is required on this device.");
        }

        byte[] nonce = DecodeBase64(envelope.Nonce, SyncCrypto.NonceSize, "nonce");
        byte[] ciphertext;
        if (envelope.ChunkCount > 0)
        {
            var chunks = new List<byte[]>(envelope.ChunkCount);
            for (int i = 0; i < envelope.ChunkCount; i++)
            {
                FirestoreDocument? chunkDoc;
                try
                {
                    chunkDoc = await _firestore.GetDocumentAsync(ChunkPath(session.Uid, envelope.Revision, i), session.IdToken, cancellationToken).ConfigureAwait(false);
                }
                catch (FirebaseApiException ex) when (ex.StatusCode != 401)
                {
                    throw MapApiException(ex);
                }
                if (chunkDoc is null) throw new SyncException(SyncError.CorruptData, "A cloud sync chunk is missing.");
                long rev = FirestoreValues.Long(chunkDoc.Fields, "revision");
                long idx = FirestoreValues.Long(chunkDoc.Fields, "index");
                string? data = FirestoreValues.String(chunkDoc.Fields, "data");
                if (rev != envelope.Revision || idx != i || string.IsNullOrEmpty(data))
                    throw new SyncException(SyncError.CorruptData, "A cloud sync chunk is invalid.");
                try { chunks.Add(Convert.FromBase64String(data)); }
                catch (FormatException ex) { throw new SyncException(SyncError.CorruptData, "A cloud sync chunk is corrupted.", ex); }
            }
            ciphertext = SyncCrypto.Join(chunks);
        }
        else
        {
            ciphertext = DecodeBase64(envelope.Ciphertext, -1, "ciphertext");
        }
        try
        {
            SyncPayload payload = SyncCrypto.Unseal(ciphertext, nonce, key, session.Uid, envelope.Revision,
                envelope.ChunkCount, salt, envelope.Iterations);
            return (key, payload);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(key);
            throw;
        }
    }

    private async Task<(SyncPayload Payload, int Revision)> PushAsync(
        FirebaseSession session,
        FirestoreDocument? existingManifest,
        SyncEnvelope? oldEnvelope,
        SyncPayload payload,
        byte[] key,
        byte[] salt,
        int iterations,
        int newRevision,
        CancellationToken cancellationToken)
    {
        var toPush = new SyncPayload
        {
            Settings = payload.Settings ?? new SyncableSettings(),
            Snippets = SyncMerge.Clean(payload.Snippets),
            UpdatedAtUtc = DateTimeOffset.UtcNow.ToString("O"),
            DeviceId = _deviceId
        };
        SealedPayload sealedPayload = SyncCrypto.Seal(toPush, key, session.Uid, newRevision, salt, iterations);
        bool chunked = sealedPayload.ChunkCount > 0;
        var envelope = new SyncEnvelope
        {
            Format = SyncCrypto.FormatId,
            Version = SyncCrypto.Version,
            Revision = newRevision,
            Kdf = SyncCrypto.KdfName,
            Iterations = iterations,
            Salt = Convert.ToBase64String(salt),
            Nonce = Convert.ToBase64String(sealedPayload.Nonce),
            Ciphertext = chunked ? string.Empty : Convert.ToBase64String(sealedPayload.Ciphertext),
            ChunkCount = sealedPayload.ChunkCount,
            Size = sealedPayload.Ciphertext.Length,
            UpdatedAt = toPush.UpdatedAtUtc,
            DeviceId = _deviceId
        };
        var writes = new List<FirestoreWrite>();
        if (chunked)
        {
            IReadOnlyList<byte[]> chunks = SyncCrypto.Split(sealedPayload.Ciphertext);
            for (int i = 0; i < chunks.Count; i++)
            {
                writes.Add(FirestoreWrite.Create(ChunkPath(session.Uid, newRevision, i), new Dictionary<string, object?>
                {
                    ["revision"] = (long)newRevision,
                    ["index"] = (long)i,
                    ["data"] = Convert.ToBase64String(chunks[i])
                }));
            }
        }
        Dictionary<string, object?> manifestFields = EnvelopeToFields(envelope);
        if (existingManifest is null)
        {
            writes.Add(FirestoreWrite.Create(ManifestPath(session.Uid), manifestFields));
        }
        else
        {
            if (string.IsNullOrWhiteSpace(existingManifest.UpdateTime))
                throw new SyncException(SyncError.ServerError, "Cloud sync metadata is missing an update token.");
            writes.Add(FirestoreWrite.Update(ManifestPath(session.Uid), manifestFields, existingManifest.UpdateTime));
        }
        if (oldEnvelope is not null && oldEnvelope.ChunkCount > 0 && oldEnvelope.Revision != newRevision)
        {
            for (int i = 0; i < oldEnvelope.ChunkCount; i++)
                writes.Add(FirestoreWrite.Delete(ChunkPath(session.Uid, oldEnvelope.Revision, i)));
        }
        try
        {
            await _firestore.CommitAsync(writes, session.IdToken, cancellationToken).ConfigureAwait(false);
        }
        catch (FirebaseApiException ex) when (ex.StatusCode != 401)
        {
            throw MapApiException(ex);
        }
        return (toPush, newRevision);
    }

    private async Task<FirebaseSession> RequireSessionAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        FirebaseSession? session;
        try
        {
            session = await _authorize(forceRefresh, cancellationToken).ConfigureAwait(false);
        }
        catch (FirebaseAuthException ex)
        {
            if (ex.Code is FirebaseAuthError.Network or FirebaseAuthError.Timeout)
                throw new SyncException(SyncError.Network, "Could not reach Google sign-in: " + ex.Message, ex);
            throw new SyncException(SyncError.AuthRequired, "Google sign-in is required: " + ex.Message, ex);
        }
        return session ?? throw new SyncException(SyncError.AuthRequired, "Google sign-in is required.");
    }

    private void EnsureConfigured()
    {
        if (!_config.IsConfigured)
            throw new SyncException(SyncError.NotConfigured, "Firebase is not configured in this build.");
    }

    private static SyncEnvelope ParseEnvelope(FirestoreDocument doc)
    {
        Dictionary<string, object?> f = doc.Fields;
        string? format = FirestoreValues.String(f, "format");
        long version = FirestoreValues.Long(f, "version");
        long revision = FirestoreValues.Long(f, "revision");
        string? kdf = FirestoreValues.String(f, "kdf");
        long iterations = FirestoreValues.Long(f, "iterations");
        string? salt = FirestoreValues.String(f, "salt");
        string? nonce = FirestoreValues.String(f, "nonce");
        string? ciphertext = FirestoreValues.String(f, "ciphertext");
        long chunkCount = FirestoreValues.Long(f, "chunkCount");
        long size = FirestoreValues.Long(f, "size");
        if (format != SyncCrypto.FormatId || version != SyncCrypto.Version || kdf != SyncCrypto.KdfName ||
            revision < 1 || revision > int.MaxValue || iterations < SyncCrypto.MinIterations || iterations > SyncCrypto.MaxIterations ||
            string.IsNullOrEmpty(salt) || string.IsNullOrEmpty(nonce) || chunkCount is < 0 or > 16 ||
            (chunkCount == 0 && string.IsNullOrEmpty(ciphertext)))
            throw new SyncException(SyncError.CorruptData, "Cloud sync metadata is invalid.");
        return new SyncEnvelope
        {
            Format = format,
            Version = (int)version,
            Revision = (int)revision,
            Kdf = kdf,
            Iterations = (int)iterations,
            Salt = salt,
            Nonce = nonce,
            Ciphertext = ciphertext ?? string.Empty,
            ChunkCount = (int)chunkCount,
            Size = (int)Math.Clamp(size, 0, int.MaxValue),
            UpdatedAt = FirestoreValues.String(f, "updatedAt") ?? string.Empty,
            DeviceId = FirestoreValues.String(f, "deviceId") ?? string.Empty
        };
    }

    private static Dictionary<string, object?> EnvelopeToFields(SyncEnvelope e) => new()
    {
        ["format"] = e.Format,
        ["version"] = (long)e.Version,
        ["revision"] = (long)e.Revision,
        ["kdf"] = e.Kdf,
        ["iterations"] = (long)e.Iterations,
        ["salt"] = e.Salt,
        ["nonce"] = e.Nonce,
        ["ciphertext"] = e.Ciphertext,
        ["chunkCount"] = (long)e.ChunkCount,
        ["size"] = (long)e.Size,
        ["updatedAt"] = e.UpdatedAt,
        ["deviceId"] = e.DeviceId
    };

    private static byte[] DecodeBase64(string? value, int expectedLength, string name)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new SyncException(SyncError.CorruptData, "Cloud sync " + name + " is missing.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(value); }
        catch (FormatException ex) { throw new SyncException(SyncError.CorruptData, "Cloud sync " + name + " is invalid.", ex); }
        if (expectedLength > 0 && bytes.Length != expectedLength)
            throw new SyncException(SyncError.CorruptData, "Cloud sync " + name + " has an invalid length.");
        if (bytes.Length == 0) throw new SyncException(SyncError.CorruptData, "Cloud sync " + name + " is empty.");
        return bytes;
    }

    private static SyncPayload NormalizePayload(SyncPayload payload) => new()
    {
        Settings = payload.Settings ?? new SyncableSettings(),
        Snippets = SyncMerge.Clean(payload.Snippets),
        UpdatedAtUtc = payload.UpdatedAtUtc ?? string.Empty,
        DeviceId = payload.DeviceId ?? string.Empty
    };

    private static string ManifestPath(string uid) => $"users/{uid}/sync/state";

    private static string ChunkPath(string uid, int revision, int index) => $"users/{uid}/sync/r{revision}-{index}";

    private static bool IsAppCheckRejection(string? message)
    {
        string text = (message ?? string.Empty).ToLowerInvariant();
        return text.Contains("app check") || text.Contains("app_check") || text.Contains("appcheck");
    }

    private static SyncException MapApiException(FirebaseApiException ex) => ex.StatusCode switch
    {
        401 when IsAppCheckRejection(ex.Message) =>
            new SyncException(SyncError.PermissionDenied, "Firebase App Check rejected cloud sync: " + ex.Message, ex),
        403 when IsAppCheckRejection(ex.Message) =>
            new SyncException(SyncError.PermissionDenied, "Firebase App Check rejected cloud sync: " + ex.Message, ex),
        401 => new SyncException(SyncError.AuthRequired, "Google sign-in expired; sign in again.", ex),
        403 => new SyncException(SyncError.PermissionDenied, "Firestore denied access: " + ex.Message, ex),
        429 => new SyncException(SyncError.QuotaExceeded, "Cloud quota exceeded; try again later.", ex),
        408 or 0 => new SyncException(SyncError.Network, "Could not reach cloud sync: " + ex.Message, ex),
        413 => new SyncException(SyncError.PayloadTooLarge, "Cloud sync payload is too large.", ex),
        400 when string.Equals(ex.Status, "FAILED_PRECONDITION", StringComparison.OrdinalIgnoreCase) =>
            new SyncException(SyncError.ServerError, "Cloud data changed on another device; run sync again.", ex),
        _ => new SyncException(SyncError.ServerError, "Cloud sync failed: " + ex.Message, ex)
    };

    private SyncLocalState? LoadState()
    {
        if (_state is not null) return _state;
        try
        {
            if (!File.Exists(_statePath)) return null;
            var info = new FileInfo(_statePath);
            if (info.Length <= 0 || info.Length > MaxStateBytes) return null;
            byte[] protectedBytes = File.ReadAllBytes(_statePath);
            byte[] compressed = LocalSecretStore.Unprotect(protectedBytes, StateScope);
            byte[] json = DecompressState(compressed);
            SyncLocalState? state = JsonSerializer.Deserialize<SyncLocalState>(json, SyncJson.Options);
            CryptographicOperations.ZeroMemory(json);
            if (state is null || string.IsNullOrWhiteSpace(state.Uid) || state.SaltBytes is null) return null;
            _state = state;
            return state;
        }
        catch
        {
            return null;
        }
    }

    private bool SaveState(SyncLocalState state)
    {
        _activeToken.ThrowIfCancellationRequested();
        if (state.BasePayload is not null) state.BasePayload = SyncMerge.ClonePayload(state.BasePayload);
        if (state.CachedKey is not null) state.CachedKey = state.CachedKey.ToArray();
        _state = state;
        try
        {
            string? dir = Path.GetDirectoryName(_statePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(state, SyncJson.Options);
            byte[] compressed = CompressState(json);
            byte[] protectedBytes = LocalSecretStore.Protect(compressed, StateScope);
            AtomicFile.WriteAllBytes(_statePath, protectedBytes);
            CryptographicOperations.ZeroMemory(json);
            _lastStateSaved = true;
            return true;
        }
        catch
        {
            // Local state caching is best effort; sync still works with the passphrase next time,
            // but the caller reports StateSaved=false so the UI can warn once.
            _lastStateSaved = false;
            return false;
        }
    }

    /// <summary>False when the last local state (cached sync key) could not be written to disk.</summary>
    public bool LastStateSaved => _lastStateSaved;

    private static byte[] CompressState(byte[] data)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
            gzip.Write(data, 0, data.Length);
        return output.ToArray();
    }

    private static byte[] DecompressState(byte[] compressed)
    {
        using var input = new MemoryStream(compressed, writable: false);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        byte[] buffer = new byte[81920];
        int read;
        while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (output.Length + read > MaxStateBytes)
                throw new InvalidDataException("Sync state exceeds the size limit.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private sealed class SyncLocalState
    {
        public string Uid { get; set; } = string.Empty;
        public int Revision { get; set; }
        public string Salt { get; set; } = string.Empty;
        public int Iterations { get; set; } = SyncCrypto.DefaultIterations;
        public byte[]? CachedKey { get; set; }
        public SyncPayload? BasePayload { get; set; }

        [JsonIgnore]
        public byte[]? SaltBytes
        {
            get
            {
                try { return string.IsNullOrEmpty(Salt) ? null : Convert.FromBase64String(Salt); }
                catch { return null; }
            }
        }
    }
}
