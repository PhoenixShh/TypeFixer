using System.Windows;
using System.Windows.Threading;
using TypeFlow.App.Controls;
using TypeFlow.App.Localization;
using TypeFlow.Core;

namespace TypeFlow.App.Services;

/// <summary>
/// App-level coordinator for optional Google sign-in, E2E encrypted sync and Gemini AI.
/// Everything is opt-in; nothing is sent unless the user signed in, enabled sync/AI and acted.
/// </summary>
public static class CloudService
{
    private static readonly SemaphoreSlim AuthGate = new(1, 1);
    private static FirebaseAuthClient? _auth;
    private static FirebaseAppCheckProvider? _appCheck;
    private static AiService? _ai;
    private static SyncService? _sync;
    private static FirebaseSession? _session;
    private static DispatcherTimer? _timer;
    private static bool _initialized;
    private static bool _applying;
    private static bool _autoBusy;
    private static int _sessionEpoch;
    private static CancellationTokenSource _opsCts = new();

    public static event Action? StateChanged;

    public static FirebaseClientConfig Config => FirebaseConfig.Current;
    public static bool IsConfigured => Config.IsConfigured;
    public static bool IsSignedIn => _session is not null;
    public static string Email => _session?.Email ?? string.Empty;
    public static string DisplayName => string.IsNullOrWhiteSpace(_session?.DisplayName) ? Email : _session!.DisplayName!;
    public static string LastStatus { get; private set; } = string.Empty;
    public static StatusKind LastStatusKind { get; private set; } = StatusKind.Neutral;
    public static bool IsAiConsentGranted => AppState.Settings.AiConsentVersion >= AppSettings.CurrentAiConsentVersion;

    private static void SetLast(string text, StatusKind kind)
    {
        LastStatus = text;
        LastStatusKind = kind;
        Raise();
    }

    public static bool IsAiAvailable
    {
        get
        {
            if (!IsAiConsentGranted) return false;
            string provider = AppState.Settings.AiProvider;
            if (AiProviders.IsCloud(provider))
                return Config.CloudAiAvailable && _session is not null;
            AiProviderPreset preset = AiProviders.Resolve(provider);
            if (preset.Protocol == AiProtocol.FirebaseAi)
                return IsConfigured && _session is not null;
            return !preset.RequiresKey || ByokKeyStore.Load(provider) is not null;
        }
    }

    /// <summary>Why AI cannot run right now, or null when it is ready.</summary>
    public static AiError? AiNotReadyReason()
    {
        if (!IsAiConsentGranted) return AiError.ConsentRequired;
        string provider = AppState.Settings.AiProvider;
        if (AiProviders.IsCloud(provider))
        {
            if (!IsConfigured) return AiError.NotConfigured;
            if (!Config.CloudAiAvailable) return AiError.CloudUnavailable;
            return _session is null ? AiError.AuthRequired : null;
        }
        AiProviderPreset preset = AiProviders.Resolve(provider);
        if (preset.Protocol == AiProtocol.FirebaseAi)
        {
            if (!IsConfigured) return AiError.NotConfigured;
            return _session is null ? AiError.NotSignedIn : null;
        }
        return preset.RequiresKey && ByokKeyStore.Load(provider) is null ? AiError.MissingKey : null;
    }

    public static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        _appCheck = new FirebaseAppCheckProvider(Config);
        _ai = new AiService(Config, appCheck: _appCheck);
        if (Config.IsConfigured)
        {
            _auth = new FirebaseAuthClient(Config, url =>
            {
                OperationRunner.OpenSafeUrl(url);
                return Task.CompletedTask;
            }, appCheck: _appCheck);
            _session = FirebaseSessionStore.Load();
            _sync = CreateSyncService();
            MigrateAiProviderToGoogle();
        }
        AppState.SettingsChanged += OnLocalChanged;
        AppState.SnippetsChanged += OnLocalChanged;
        ScheduleAutoSync(8);
    }

    /// <summary>
    /// 1.7.0 stored "gemini" as the default provider without a key. When this build carries a
    /// Firebase project, those users move once to the Google-account provider that needs no key;
    /// a stored Gemini key keeps the user on Gemini.
    /// </summary>
    private static void MigrateAiProviderToGoogle()
    {
        AppSettings settings = AppState.Settings;
        if (settings.AiProvider != AiProviders.Gemini || !Config.GoogleAiAvailable) return;
        if (ByokKeyStore.Load(AiProviders.Gemini) is not null) return;
        settings.AiProvider = AiProviders.Firebase;
        AppState.SaveSettings();
    }

    private static SyncPayload CapturePayloadOnUi()
    {
        // Settings and snippets belong to the UI thread; sync may run on a pool thread.
        Dispatcher? dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
            return dispatcher.Invoke(() => AppState.CaptureSyncPayload());
        return AppState.CaptureSyncPayload();
    }

    private static SyncService CreateSyncService()
    {
        return new SyncService(
            Config,
            new FirestoreRestClient(Config, appCheck: _appCheck),
            AuthorizeAsync,
            CapturePayloadOnUi,
            payload =>
            {
                _applying = true;
                try
                {
                    Dispatcher? dispatcher = Application.Current?.Dispatcher;
                    if (dispatcher is not null && !dispatcher.CheckAccess())
                        return dispatcher.Invoke(() => AppState.ApplySyncPayload(payload));
                    return AppState.ApplySyncPayload(payload);
                }
                finally { _applying = false; }
            },
            Path.Combine(AppPaths.DataDirectory, "sync-state.bin"),
            AppState.GetOrCreateDeviceId());
    }

    private static async Task<FirebaseSession?> AuthorizeAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        if (_auth is null || _session is null || !Config.IsConfigured) return null;
        int epoch = Volatile.Read(ref _sessionEpoch);
        await AuthGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (epoch != Volatile.Read(ref _sessionEpoch) || _session is null) return null;
            FirebaseSession current = _session;
            FirebaseSession fresh;
            try
            {
                fresh = await _auth.EnsureFreshAsync(current, forceRefresh, cancellationToken).ConfigureAwait(false);
            }
            catch (FirebaseAuthException ex) when (ex.Code == FirebaseAuthError.RefreshFailed)
            {
                if (epoch == Volatile.Read(ref _sessionEpoch) && _session is not null)
                {
                    _session = null;
                    FirebaseSessionStore.Delete();
                    SetLast(Loc.Get("CloudSessionExpired"), StatusKind.Warning);
                }
                return null;
            }
            // A sign-out or a new sign-in while the refresh was in flight wins over this result.
            if (epoch != Volatile.Read(ref _sessionEpoch) || _session is null) return null;
            _session = fresh;
            if (!FirebaseSessionStore.Save(fresh))
                SetLast(Loc.Get("CloudSessionSaveFailed"), StatusKind.Warning);
            return fresh;
        }
        finally
        {
            AuthGate.Release();
        }
    }

    private static void CancelOperations()
    {
        CancellationTokenSource old = Interlocked.Exchange(ref _opsCts, new CancellationTokenSource());
        try { old.Cancel(); } catch { }
        old.Dispose();
    }

    public static async Task<FirebaseSession> SignInAsync(CancellationToken cancellationToken = default)
    {
        if (!IsConfigured || _auth is null)
            throw new FirebaseAuthException(FirebaseAuthError.NotConfigured, "Firebase is not configured in this build.");
        if (!Config.IsGoogleSignInConfigured)
            throw new FirebaseAuthException(FirebaseAuthError.NotConfigured, "Google sign-in is not configured in this build.");
        SetLast(Loc.Get("CloudOpeningBrowser"), StatusKind.Info);
        int epoch = Interlocked.Increment(ref _sessionEpoch);
        FirebaseSession session = await _auth.SignInWithGoogleAsync(cancellationToken);
        if (epoch != Volatile.Read(ref _sessionEpoch))
            throw new FirebaseAuthException(FirebaseAuthError.Cancelled, "Sign-in was cancelled.");
        CancelOperations();
        _session = session;
        bool saved = FirebaseSessionStore.Save(session);
        string signedIn = Loc.Format("CloudSignedInFormat", session.Email);
        if (saved) SetLast(signedIn, StatusKind.Success);
        else SetLast(signedIn + " " + Loc.Get("CloudSessionSaveFailed"), StatusKind.Warning);
        ScheduleAutoSync(5);
        return session;
    }

    public static void SignOut()
    {
        Interlocked.Increment(ref _sessionEpoch);
        CancelOperations();
        _session = null;
        FirebaseSessionStore.Delete();
        _sync?.TryClearLocalState();
        SetLast(Loc.Get("CloudSignedOut"), StatusKind.Info);
    }

    public static void ForgetSyncDevice()
    {
        CancelOperations();
        _sync?.TryClearLocalState();
        AppState.Settings.SyncEnabled = false;
        AppState.SaveSettings();
        SetLast(Loc.Get("CloudSyncForgotten"), StatusKind.Info);
    }

    public static async Task<SyncRemoteInfo> InspectRemoteAsync(CancellationToken cancellationToken = default)
    {
        if (_sync is null || _session is null)
            throw new SyncException(SyncError.AuthRequired, "Google sign-in is required.");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _opsCts.Token);
        return await _sync.InspectAsync(linked.Token);
    }

    public static async Task<SyncOutcome> SyncNowAsync(string? passphrase, SyncInitialPolicy policy, CancellationToken cancellationToken = default)
    {
        if (_sync is null || _session is null)
            throw new SyncException(SyncError.AuthRequired, "Google sign-in is required.");
        SyncOutcome outcome;
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _opsCts.Token);
            outcome = await _sync.SyncAsync(passphrase, policy, linked.Token);
        }
        catch (SyncException ex)
        {
            string text = DescribeSyncError(ex);
            if (_sync is not null && !_sync.LastStateSaved) text = text + " " + Loc.Get("CloudStateSaveFailed");
            SetLast(text, ex.Code is SyncError.InvalidPassphrase or SyncError.PassphraseRequired ? StatusKind.Warning : StatusKind.Error);
            throw;
        }
        string outcomeText = DescribeSyncOutcome(outcome);
        if (!outcome.StateSaved) outcomeText = outcomeText + " " + Loc.Get("CloudStateSaveFailed");
        SetLast(outcomeText, outcome.Kind == SyncOutcomeKind.UpToDate ? StatusKind.Info : StatusKind.Success);
        if (!AppState.Settings.SyncEnabled)
        {
            AppState.Settings.SyncEnabled = true;
            AppState.SaveSettings();
        }
        return outcome;
    }

    public static async Task<SyncOutcome> ChangePassphraseAsync(string oldPassphrase, string newPassphrase, CancellationToken cancellationToken = default)
    {
        if (_sync is null || _session is null)
            throw new SyncException(SyncError.AuthRequired, "Google sign-in is required.");
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _opsCts.Token);
            SyncOutcome outcome = await _sync.ChangePassphraseAsync(oldPassphrase, newPassphrase, linked.Token);
            SetLast(Loc.Get("CloudPassChanged"), StatusKind.Success);
            return outcome;
        }
        catch (SyncException ex)
        {
            SetLast(DescribeSyncError(ex), ex.Code is SyncError.InvalidPassphrase ? StatusKind.Warning : StatusKind.Error);
            throw;
        }
    }

    public static async Task<AiResponse> RunAiAsync(AiRequest request, CancellationToken cancellationToken = default, Action<int, int>? progress = null)
    {
        _ai ??= new AiService(Config);
        if (!IsAiConsentGranted)
            throw new AiException(AiError.ConsentRequired, "AI consent has not been accepted.");
        if (AiProviders.IsCloud(AppState.Settings.AiProvider))
        {
            if (!IsConfigured)
                throw new AiException(AiError.NotConfigured, "Firebase is not configured in this build.");
            if (!Config.CloudAiAvailable)
                throw new AiException(AiError.CloudUnavailable, "The AI cloud function is not deployed for this project.");
            if (_session is null)
                throw new AiException(AiError.AuthRequired, "Google sign-in is required.");
        }
        var settings = new AiProviderSettings(AppState.Settings.AiProvider, ByokKeyStore.Load(AppState.Settings.AiProvider),
            AppState.Settings.AiByokModel, IsAiConsentGranted);
        return await _ai.RunAsync(request, settings, AuthorizeAsync, cancellationToken, progress);
    }

    /// <summary>
    /// Persists a model that AiService switched to automatically after the stored model was
    /// reported unavailable by the provider, so the next request starts with the working model.
    /// </summary>
    public static void AdoptSwitchedAiModel(AiResponse response)
    {
        if (!response.ModelSwitched || AiProviders.IsCloud(response.Provider)) return;
        AiProviderPreset? preset = AiProviders.Find(response.Provider);
        if (preset is null || preset.Protocol == AiProtocol.FirebaseAi) return;
        string model = AiService.NormalizeModel(response.Model, preset.DefaultModel);
        bool changed = false;
        if (!AppState.Settings.AiModels.TryGetValue(preset.Id, out string? stored) || stored != model)
        {
            AppState.Settings.AiModels[preset.Id] = model;
            changed = true;
        }
        // A long-running request may finish after the user switched to another provider: never
        // overwrite the currently selected provider's model with the other provider's fallback.
        if (string.Equals(AppState.Settings.AiProvider, preset.Id, StringComparison.OrdinalIgnoreCase) &&
            AppState.Settings.AiByokModel != model)
        {
            AppState.Settings.AiByokModel = model;
            changed = true;
        }
        if (changed) AppState.SaveSettings();
    }

    public static async Task<AiResponse> RunAiImageAsync(AiVisionRequest request, CancellationToken cancellationToken = default)
    {
        _ai ??= new AiService(Config);
        if (!IsAiConsentGranted)
            throw new AiException(AiError.ConsentRequired, "AI consent has not been accepted.");
        var settings = new AiProviderSettings(AppState.Settings.AiProvider, ByokKeyStore.Load(AppState.Settings.AiProvider),
            AppState.Settings.AiByokModel, IsAiConsentGranted);
        return await _ai.RunImageAsync(request, settings, AuthorizeAsync, cancellationToken);
    }

    /// <summary>
    /// Loads the model list of a BYOK provider from its fixed /models endpoint. Throws
    /// <see cref="AiException"/> (mapped by <see cref="DescribeAiError"/>) on failure.
    /// </summary>
    public static Task<IReadOnlyList<string>> ListModelsAsync(string providerId, CancellationToken cancellationToken = default)
    {
        _ai ??= new AiService(Config);
        return _ai.ListModelsAsync(providerId, ByokKeyStore.Load(providerId), cancellationToken);
    }

    public static bool EnsureAiConsent(Window? owner)
    {
        if (IsAiConsentGranted) return true;
        bool accepted = Controls.Dialogs.Confirm(owner, Loc.Get("AiConsentTitle"), Loc.Get("AiConsentPrompt"), Controls.DialogKind.Question,
            primary: Loc.Get("CommonAccept"), secondary: Loc.Get("CommonCancel"));
        if (!accepted) return false;
        AppState.Settings.AiConsentVersion = AppSettings.CurrentAiConsentVersion;
        AppState.SaveSettings();
        Raise();
        return true;
    }

    public static string DescribeSyncOutcome(SyncOutcome outcome) => outcome.Kind switch
    {
        SyncOutcomeKind.Pulled => Loc.Get("CloudSyncPulled"),
        SyncOutcomeKind.Pushed => Loc.Get("CloudSyncPushed"),
        SyncOutcomeKind.Merged => Loc.Get("CloudSyncMerged"),
        _ => Loc.Get("CloudSyncUpToDate")
    };

    public static string DescribeSyncError(SyncException ex) => ex.Code switch
    {
        SyncError.NotConfigured => Loc.Get("CloudNotConfigured"),
        SyncError.AuthRequired => Loc.Get("CloudNeedSignIn"),
        SyncError.PassphraseRequired => Loc.Get("CloudNeedPassphrase"),
        SyncError.InvalidPassphrase => Loc.Get("CloudWrongPassphrase"),
        SyncError.CorruptData => Loc.Get("CloudCorruptData"),
        SyncError.PermissionDenied => string.IsNullOrWhiteSpace(ex.Message)
            ? Loc.Get("CloudPermissionDenied")
            : Loc.Format("CloudPermissionDeniedFormat", ShortenDetail(ex.Message)),
        SyncError.Network => Loc.Get("CloudSyncNetwork"),
        SyncError.QuotaExceeded => Loc.Get("CloudSyncQuota"),
        SyncError.PayloadTooLarge => Loc.Get("CloudPayloadTooLarge"),
        SyncError.RollbackDetected => Loc.Get("CloudRollbackDetected"),
        _ => Loc.Get("CloudSyncFailed")
    };

    public static string DescribeAuthError(FirebaseAuthException ex) => ex.Code switch
    {
        FirebaseAuthError.NotConfigured => Loc.Get("CloudNotConfigured"),
        FirebaseAuthError.Cancelled => Loc.Get("CloudSignInCancelled"),
        FirebaseAuthError.Timeout => Loc.Get("CloudSignInTimeout"),
        FirebaseAuthError.Network => Loc.Get("CloudSignInNetwork"),
        FirebaseAuthError.AppCheckFailed => Loc.Get("CloudSignInAppCheck"),
        _ => string.IsNullOrWhiteSpace(ex.Message)
            ? Loc.Get("CloudSignInFailed")
            : Loc.Format("CloudSignInFailedFormat", ShortenDetail(ex.Message))
    };

    private static string ShortenDetail(string text)
    {
        string clean = string.Join(" ", (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return clean.Length <= 180 ? clean : clean[..177] + "...";
    }

    public static string DescribeAiError(AiException ex) => ex.Code switch
    {
        AiError.NotConfigured => Loc.Get("AiErrorNotConfigured"),
        AiError.ConsentRequired => Loc.Get("AiErrorConsentRequired"),
        AiError.NotSignedIn or AiError.AuthRequired => Loc.Get("AiErrorAuthRequired"),
        AiError.MissingKey => Loc.Get("AiErrorMissingKey"),
        AiError.InvalidInput => Loc.Get("AiErrorInvalidInput"),
        AiError.ProviderRejected => Loc.Format("AiErrorProviderRejectedFormat", DescribeProviderDetail(ex)),
        AiError.InputTooLong => Loc.Get("AiErrorInputTooLong"),
        AiError.InputLimit => Loc.Format("AiErrorInputLimitFormat", Loc.Number(AiPromptBuilder.MaxTotalChars)),
        AiError.QuotaExceeded => string.IsNullOrWhiteSpace(ex.ProviderMessage)
            ? Loc.Get("AiErrorQuotaExceeded")
            : Loc.Format("AiErrorQuotaDetailFormat", Loc.Get("AiErrorQuotaExceeded"), AiErrorDetail.Shorten(ex.ProviderMessage)),
        AiError.ModelListUnavailable => Loc.Get("AiErrorModelListUnavailable"),
        AiError.ProviderRemoved => Loc.Get("AiErrorProviderRemoved"),
        AiError.Network => Loc.Get("AiErrorNetwork"),
        AiError.ModelNotFound => Loc.Get("AiErrorModelNotFound"),
        AiError.ProviderUnavailable => Loc.Get("AiErrorProviderUnavailable"),
        AiError.Timeout => Loc.Get("AiErrorTimeout"),
        AiError.RegionBlocked => Loc.Get("AiErrorRegionBlocked"),
        AiError.CloudUnavailable => Loc.Get("AiErrorCloudUnavailable"),
        AiError.VisionUnsupported => Loc.Get("AiErrorVisionUnsupported"),
        AiError.ServiceNotEnabled => Loc.Get("AiErrorServiceNotEnabled"),
        AiError.AppCheckFailed => Loc.Get("AiErrorAppCheckFailed"),
        _ => Loc.Get("AiErrorProviderError")
    };

    private static string DescribeProviderDetail(AiException ex)
    {
        string detail = AiErrorDetail.Shorten(ex.ProviderMessage ?? ex.Message);
        return detail.Length == 0 ? Loc.Get("AiErrorUnknownDetail") : detail;
    }

    private static void OnLocalChanged()
    {
        if (_applying) return;
        ScheduleAutoSync(5);
    }

    private static void ScheduleAutoSync(int delaySeconds)
    {
        if (!_initialized || _applying || _sync is null || _session is null || !Config.IsConfigured) return;
        if (!AppState.Settings.SyncEnabled || !AppState.Settings.SyncAuto) return;
        Dispatcher? dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return;
        dispatcher.BeginInvoke(new Action(() =>
        {
            if (_timer is null)
            {
                _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(delaySeconds) };
                _timer.Tick += async (_, _) =>
                {
                    _timer?.Stop();
                    await TryAutoSyncAsync();
                };
            }
            else
            {
                _timer.Interval = TimeSpan.FromSeconds(delaySeconds);
            }
            _timer.Stop();
            _timer.Start();
        }));
    }

    private static async Task TryAutoSyncAsync()
    {
        if (_autoBusy || _applying || _sync is null || _session is null || !Config.IsConfigured) return;
        if (!AppState.Settings.SyncEnabled || !AppState.Settings.SyncAuto) return;
        _autoBusy = true;
        try
        {
            SyncOutcome outcome = await _sync.SyncAsync(null, SyncInitialPolicy.Merge, _opsCts.Token);
            string text = DescribeSyncOutcome(outcome);
            if (!outcome.StateSaved) text = text + " " + Loc.Get("CloudStateSaveFailed");
            if (outcome.AppliedRemote || outcome.Pushed)
                SetLast(text, outcome.Kind == SyncOutcomeKind.UpToDate ? StatusKind.Info : StatusKind.Success);
        }
        catch (OperationCanceledException)
        {
            // Signed out or sync was cancelled; no status change needed.
        }
        catch (SyncException ex)
        {
            // A missing/stale passphrase is a steady state on this device; the sync card already
            // shows it as a chip, so auto-sync must not republish the same error line every time.
            if (ex.Code is SyncError.PassphraseRequired or SyncError.InvalidPassphrase) return;
            SetLast(DescribeSyncError(ex), StatusKind.Error);
        }
        catch
        {
            SetLast(Loc.Get("CloudSyncFailed"), StatusKind.Error);
        }
        finally
        {
            _autoBusy = false;
        }
    }

    private static void Raise()
    {
        if (Application.Current?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(new Action(() => StateChanged?.Invoke()));
            return;
        }
        StateChanged?.Invoke();
    }
}
