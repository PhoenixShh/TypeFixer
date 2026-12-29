using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using TypeFlow.App.Controls;
using TypeFlow.App.Localization;
using TypeFlow.App.Services;
using TypeFlow.Core;

namespace TypeFlow.App;

public partial class CloudWindow : ChromeWindow
{
    private sealed class ChoiceItem
    {
        public string Code { get; init; } = "";
        public string Name { get; init; } = "";
        public bool IsAction { get; init; }
        public override string ToString() => Name;
    }

    private const string AddCustomCode = "__add_custom__";
    private const string RestoreDefaultsCode = "__restore_defaults__";

    private bool _loading = true;
    private bool _busy;
    private CancellationTokenSource? _cts;
    private bool _hasCachedKey;
    private bool _remoteExists;
    private bool _infoLoaded;
    private readonly Dictionary<string, List<string>> _modelCache = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _modelsCts;
    private int _modelsRequestId;
    private bool _modelsLoading;
    private bool _syncingModel;
    private bool _syncingProvider;
    private string? _modelItemsProvider;

    public CloudWindow()
    {
        InitializeComponent();
        EnableWindowMemory(WindowMemory.CloudKey);
        EnableContentAutoFit();
        AiProviderCombo.ItemContainerStyle = (Style)FindResource("DarkComboItem");
        AiModelBox.ItemContainerStyle = (Style)FindResource("DarkComboItem");
        LoadValues();
        _loading = false;
        CloudService.StateChanged += OnCloudStateChanged;
        Loc.LanguageChanged += OnLanguageChanged;
        Loaded += async (_, _) =>
        {
            Task info = RefreshInfoAsync();
            Task models = RefreshModelListAsync(AppState.Settings.AiProvider, force: false, silent: true);
            await Task.WhenAll(info, models);
        };
        Closed += (_, _) =>
        {
            CloudService.StateChanged -= OnCloudStateChanged;
            Loc.LanguageChanged -= OnLanguageChanged;
            try { _cts?.Cancel(); _cts?.Dispose(); } catch { }
            try { _modelsCts?.Cancel(); _modelsCts?.Dispose(); } catch { }
        };
    }

    public void LoadDemo()
    {
        // Preview/demo state: provider chip, hint and buttons come from the real state so the
        // rendered previews match what a signed-out user sees.
        RefreshState();
        CloudStatus.SetStatus(Loc.Get("CloudStatusReady"), StatusKind.Neutral);
    }

    private void Populate()
    {
        string selected = AppState.Settings.AiProvider;
        var items = new List<ChoiceItem>();
        if (CloudService.Config.CloudAiAvailable)
            items.Add(new ChoiceItem { Code = AiProviders.Cloud, Name = Loc.Get("CloudAiProviderCloud") });
        if (CloudService.Config.GoogleAiAvailable)
            items.Add(new ChoiceItem { Code = AiProviders.Firebase, Name = Loc.Get("AiProviderFirebase") });
        var hidden = new HashSet<string>(AppState.Settings.AiHiddenProviders ?? new(), StringComparer.OrdinalIgnoreCase);
        foreach (AiProviderPreset preset in AiProviders.All)
        {
            // The Google-account provider is listed above only when this build can sign in.
            if (preset.Id == AiProviders.Firebase || hidden.Contains(preset.Id)) continue;
            items.Add(new ChoiceItem { Code = preset.Id, Name = AiProviderText.Name(preset) });
        }
        foreach (AiProviderPreset preset in AiProviders.Custom)
            items.Add(new ChoiceItem { Code = preset.Id, Name = AiProviderText.Name(preset) });
        items.Add(new ChoiceItem { Code = AddCustomCode, Name = Loc.Get("CloudAiAddCustomProvider"), IsAction = true });
        if (hidden.Count > 0)
            items.Add(new ChoiceItem { Code = RestoreDefaultsCode, Name = Loc.Get("CloudAiRestoreProviders"), IsAction = true });
        AiProviderCombo.ItemsSource = items;
        AiProviderCombo.SelectedItem = items.FirstOrDefault(i => !i.IsAction && string.Equals(i.Code, selected, StringComparison.OrdinalIgnoreCase))
                                       ?? items.FirstOrDefault(i => !i.IsAction);
    }

    private static List<string> VisibleProviderIds()
    {
        var ids = new List<string>();
        if (CloudService.Config.CloudAiAvailable) ids.Add(AiProviders.Cloud);
        if (CloudService.Config.GoogleAiAvailable) ids.Add(AiProviders.Firebase);
        var hidden = new HashSet<string>(AppState.Settings.AiHiddenProviders ?? new(), StringComparer.OrdinalIgnoreCase);
        foreach (AiProviderPreset preset in AiProviders.All)
        {
            if (preset.Id != AiProviders.Firebase && !hidden.Contains(preset.Id)) ids.Add(preset.Id);
        }
        foreach (AiProviderPreset preset in AiProviders.Custom) ids.Add(preset.Id);
        return ids;
    }

    private void LoadValues()
    {
        bool previous = _loading;
        _loading = true;
        ChkSyncAuto.IsChecked = AppState.Settings.SyncAuto;
        ChkSyncEnabled.IsChecked = AppState.Settings.SyncEnabled;
        AiModelText.Text = AppState.Settings.AiByokModel;
        ApplyModelItems(AppState.Settings.AiProvider, AppState.Settings.AiByokModel);
        ChkAiConsent.IsChecked = CloudService.IsAiConsentGranted;
        Populate();
        _loading = previous;
        RefreshState();
    }

    private void RefreshState()
    {
        bool configured = CloudService.IsConfigured;
        bool googleConfigured = configured && CloudService.Config.IsGoogleSignInConfigured;
        bool signedIn = CloudService.IsSignedIn;
        bool busy = _busy;

        if (!configured)
            AccountText.Text = Loc.Get("CloudNotConfigured");
        else if (!googleConfigured)
            AccountText.Text = Loc.Get("CloudGoogleNotConfigured");
        else if (signedIn)
            AccountText.Text = Loc.Format("CloudSignedInAsFormat", CloudService.DisplayName, CloudService.Email);
        else
            AccountText.Text = Loc.Get("CloudAccountSignedOut");

        BtnSignIn.Visibility = googleConfigured && !signedIn ? Visibility.Visible : Visibility.Collapsed;
        BtnSignOut.Visibility = signedIn ? Visibility.Visible : Visibility.Collapsed;
        BtnSignIn.IsEnabled = googleConfigured && !signedIn && !busy;
        BtnSignOut.IsEnabled = signedIn && !busy;

        bool canSync = configured && signedIn && !busy;
        ChkSyncEnabled.IsEnabled = canSync;
        ChkSyncAuto.IsEnabled = canSync;
        BtnSyncNow.IsEnabled = canSync;
        BtnChangePass.IsEnabled = canSync;
        BtnForget.IsEnabled = canSync;
        if (ChkSyncEnabled.IsChecked != AppState.Settings.SyncEnabled) ChkSyncEnabled.IsChecked = AppState.Settings.SyncEnabled;
        if (ChkSyncAuto.IsChecked != AppState.Settings.SyncAuto) ChkSyncAuto.IsChecked = AppState.Settings.SyncAuto;
        SyncStateText.Text = !configured
            ? Loc.Get("CloudNotConfigured")
            : !signedIn
                ? Loc.Get("CloudSyncSignInHint")
                : Loc.Get("CloudSyncReadyHint");
        UpdateSyncChip();
        UpdatePassButton();

        string provider = AppState.Settings.AiProvider;
        bool cloudProvider = AiProviders.IsCloud(provider);
        AiProviderPreset preset = AiProviders.Resolve(provider);
        bool googleProvider = preset.Protocol == AiProtocol.FirebaseAi;
        bool hasKey = ByokKeyStore.Load(provider) is not null;
        AiProviderCombo.IsEnabled = !busy;
        BtnKey.IsEnabled = !busy && !cloudProvider && !googleProvider && (preset.RequiresKey || preset.IsCustom);
        BtnTestKey.IsEnabled = !busy && (cloudProvider || googleProvider ? signedIn : true);
        BtnClearKey.IsEnabled = !busy && hasKey && !cloudProvider && !googleProvider;
        BtnDeleteProvider.IsEnabled = !busy && !cloudProvider && !googleProvider && VisibleProviderIds().Count > 1;
        BtnTestKey.Content = Loc.Get(googleProvider ? "CloudAiTestConnection" : "CloudAiTestKey");
        ChkAiConsent.IsEnabled = !busy;
        if (ChkAiConsent.IsChecked != CloudService.IsAiConsentGranted) ChkAiConsent.IsChecked = CloudService.IsAiConsentGranted;
        if (AiProviderCombo.SelectedItem is ChoiceItem current &&
            (current.IsAction || !string.Equals(current.Code, provider, StringComparison.OrdinalIgnoreCase)))
        {
            _syncingProvider = true;
            try
            {
                AiProviderCombo.SelectedItem = AiProviderCombo.Items.OfType<ChoiceItem>()
                    .FirstOrDefault(i => !i.IsAction && string.Equals(i.Code, provider, StringComparison.OrdinalIgnoreCase))
                    ?? AiProviderCombo.Items.OfType<ChoiceItem>().FirstOrDefault(i => !i.IsAction);
            }
            finally
            {
                _syncingProvider = false;
            }
        }
        UpdateModelControls(provider);
        if (UsesModelList(provider))
        {
            if (!string.Equals(_modelItemsProvider, provider, StringComparison.OrdinalIgnoreCase) ||
                !(AiModelBox.SelectedItem is string selected && string.Equals(selected, AppState.Settings.AiByokModel, StringComparison.OrdinalIgnoreCase)))
                ApplyModelItems(provider, AppState.Settings.AiByokModel);
        }
        else if (!AiModelText.IsKeyboardFocused && AiModelText.Text != AppState.Settings.AiByokModel)
        {
            AiModelText.Text = AppState.Settings.AiByokModel;
        }

        string keyText;
        string keyBrush;
        if (cloudProvider)
        {
            keyText = Loc.Get("CloudAiCloudNoKey");
            keyBrush = "DimBrush";
        }
        else if (googleProvider)
        {
            keyText = signedIn ? Loc.Format("CloudAiFirebaseReady", CloudService.Email) : Loc.Get("CloudAiFirebaseSignIn");
            keyBrush = signedIn ? "SuccessBrush" : "WarningBrush";
        }
        else if (preset.IsCustom)
        {
            keyText = hasKey ? Loc.Get("CloudAiKeyStored") : Loc.Get("CloudAiKeyOptional");
            keyBrush = hasKey ? "SuccessBrush" : "DimBrush";
        }
        else if (!preset.RequiresKey)
        {
            keyText = Loc.Get("CloudAiNoKeyNeeded");
            keyBrush = "SuccessBrush";
        }
        else if (hasKey)
        {
            keyText = Loc.Get("CloudAiKeyStored");
            keyBrush = "SuccessBrush";
        }
        else
        {
            keyText = Loc.Get("CloudAiNoKey");
            keyBrush = "WarningBrush";
        }
        ByokStateText.Text = keyText;
        KeyChipDot.SetResourceReference(Shape.FillProperty, keyBrush);
        AiKeyHintText.Text = cloudProvider
            ? Loc.Get("CloudAiProviderCloudHint")
            : googleProvider
                ? Loc.Get("CloudAiFirebaseHint")
                : preset.IsCustom
                    ? Loc.Format("CloudAiCustomHintFormat", AiProviderText.Name(preset), preset.BaseUrl)
                    : Loc.Format("CloudAiKeyHintFormat", AiProviderText.Name(preset), preset.DefaultModel);
    }

    private void UpdateSyncChip()
    {
        bool configured = CloudService.IsConfigured;
        string text;
        string brushKey;
        if (!configured)
        {
            text = Loc.Get("CloudSyncChipNotConfigured");
            brushKey = "DimBrush";
        }
        else if (!CloudService.IsSignedIn)
        {
            text = Loc.Get("CloudSyncChipNeedSignIn");
            brushKey = "DimBrush";
        }
        else if (!_infoLoaded)
        {
            text = Loc.Get("CloudSyncChipChecking");
            brushKey = "DimBrush";
        }
        else if (_hasCachedKey)
        {
            text = AppState.Settings.SyncEnabled ? Loc.Get("CloudSyncChipActive") : Loc.Get("CloudSyncChipKeyReady");
            brushKey = "SuccessBrush";
        }
        else if (_remoteExists)
        {
            text = Loc.Get("CloudSyncChipNeedPassphrase");
            brushKey = "WarningBrush";
        }
        else
        {
            text = Loc.Get("CloudSyncChipNotSet");
            brushKey = "WarningBrush";
        }
        SyncChipText.Text = text;
        SyncChipDot.SetResourceReference(Shape.FillProperty, brushKey);
    }

    private void UpdatePassButton()
    {
        BtnChangePass.Content = Loc.Get(_hasCachedKey ? "CloudSyncChangePass" : "CloudSyncSetupPass");
    }

    private async Task RefreshInfoAsync()
    {
        if (!CloudService.IsConfigured || !CloudService.IsSignedIn)
        {
            _infoLoaded = true;
            _hasCachedKey = false;
            _remoteExists = false;
            if (IsLoaded) UpdateSyncChip();
            return;
        }
        if (_busy) return;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            SyncRemoteInfo info = await CloudService.InspectRemoteAsync(cts.Token);
            _hasCachedKey = info.HasCachedKey;
            _remoteExists = info.Exists;
            _infoLoaded = true;
        }
        catch
        {
            // Keep the previous chip state when the inspection fails (network etc.).
        }
        if (!IsLoaded || _busy) return;
        UpdateSyncChip();
        UpdatePassButton();
    }

    private void OnCloudStateChanged()
    {
        // Capture status with the event; the static property may already hold a newer value by
        // the time the dispatcher runs this callback.
        string text = CloudService.LastStatus;
        StatusKind kind = CloudService.LastStatusKind;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!IsLoaded) return;
            RefreshState();
            if (!string.IsNullOrEmpty(text))
                CloudStatus.SetStatus(text, kind);
        }));
    }

    private void OnLanguageChanged() => Dispatcher.BeginInvoke(new Action(() =>
    {
        if (!IsLoaded) return;
        bool previous = _loading;
        _loading = true;
        Populate();
        _loading = previous;
        RefreshState();
        if (string.IsNullOrEmpty(CloudService.LastStatus))
            CloudStatus.SetStatus(Loc.Get("CloudStatusReady"), StatusKind.Neutral);
        else
            CloudStatus.SetStatus(CloudService.LastStatus, CloudService.LastStatusKind);
    }));

    private CancellationToken BeginOperation()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        _busy = true;
        RefreshState();
        return _cts.Token;
    }

    private void EndOperation()
    {
        _busy = false;
        RefreshState();
    }

    private async void BtnSignIn_Click(object sender, RoutedEventArgs e)
    {
        CancellationToken token = BeginOperation();
        try
        {
            FirebaseSession session = await CloudService.SignInAsync(token);
            CloudStatus.SetStatus(Loc.Format("CloudSignedInFormat", session.Email), StatusKind.Success);
            _infoLoaded = false;
            EndOperation();
            await RefreshInfoAsync();
        }
        catch (FirebaseAuthException ex)
        {
            CloudStatus.SetStatus(CloudService.DescribeAuthError(ex), ex.Code == FirebaseAuthError.Cancelled ? StatusKind.Info : StatusKind.Error);
        }
        catch (OperationCanceledException)
        {
            CloudStatus.SetStatus(Loc.Get("CloudSignInCancelled"), StatusKind.Info);
        }
        catch (Exception ex)
        {
            CloudStatus.SetStatus(Loc.Format("CloudCallFailedFormat", ex.Message), StatusKind.Error);
        }
        finally
        {
            EndOperation();
        }
    }

    private void BtnSignOut_Click(object sender, RoutedEventArgs e)
    {
        if (!Dialogs.Confirm(this, Loc.Get("CloudTitle"), Loc.Get("CloudSignOutConfirm"), DialogKind.Question, danger: true))
            return;
        CloudService.SignOut();
        _hasCachedKey = false;
        _remoteExists = false;
        CloudStatus.SetStatus(Loc.Get("CloudSignedOut"), StatusKind.Info);
        RefreshState();
    }

    private async void BtnSyncNow_Click(object sender, RoutedEventArgs e) => await RunSyncFlowAsync();

    /// <summary>
    /// Manual sync: uses the cached key when there is one, otherwise asks for the passphrase once
    /// (create for an empty cloud, join for an existing one). An unreadable cloud copy offers an
    /// explicit replace action.
    /// </summary>
    private async Task RunSyncFlowAsync()
    {
        if (_busy) return;
        if (!CloudService.IsSignedIn)
        {
            CloudStatus.SetStatus(Loc.Get("CloudNeedSignIn"), StatusKind.Warning);
            return;
        }
        CancellationToken token = BeginOperation();
        try
        {
            SyncRemoteInfo info = await CloudService.InspectRemoteAsync(token);
            _hasCachedKey = info.HasCachedKey;
            _remoteExists = info.Exists;
            _infoLoaded = true;
            UpdateSyncChip();
            UpdatePassButton();

            string? passphrase = null;
            // A missing key is prompted for up front; a stale cached key (PassphraseRequired, or
            // an unreadable cloud copy on a fresh device) brings the prompt or the replace card back.
            bool promptNeeded = !info.HasCachedKey && !info.HasLocalBase;
            while (true)
            {
                if (promptNeeded)
                {
                    if (!TryPromptPassphrase(info.Exists, out passphrase)) return;
                    promptNeeded = false;
                }
                try
                {
                    SyncOutcome outcome = await CloudService.SyncNowAsync(passphrase, SyncInitialPolicy.Merge, token);
                    ReportSyncOutcome(outcome);
                    return;
                }
                catch (SyncException ex) when (ex.Code == SyncError.PassphraseRequired && passphrase is null)
                {
                    _hasCachedKey = false;
                    UpdateSyncChip();
                    UpdatePassButton();
                    promptNeeded = true;
                }
                catch (SyncException ex) when ((ex.Code == SyncError.InvalidPassphrase || ex.Code == SyncError.CorruptData)
                                               && info.Exists && !info.HasLocalBase && passphrase is not null)
                {
                    DialogOutcome choice = Dialogs.Show(this, new DialogOptions
                    {
                        Title = Loc.Get("CloudReplaceTitle"),
                        Message = Loc.Get("CloudReplacePrompt"),
                        Kind = DialogKind.Warning,
                        PrimaryText = Loc.Get("CloudReplaceAction"),
                        SecondaryText = Loc.Get("CloudReplaceRetry"),
                        TertiaryText = Loc.Get("CommonCancel"),
                        Danger = true
                    });
                    if (choice.Confirmed)
                    {
                        SyncOutcome outcome = await CloudService.SyncNowAsync(passphrase, SyncInitialPolicy.ReplaceRemote, token);
                        ReportSyncOutcome(outcome);
                        return;
                    }
                    if (choice.Secondary)
                    {
                        promptNeeded = true;
                        continue;
                    }
                    CloudStatus.SetStatus(Loc.Get(ex.Code == SyncError.CorruptData ? "CloudCorruptData" : "CloudWrongPassphrase"), StatusKind.Warning);
                    return;
                }
            }
        }
        catch (SyncException ex)
        {
            CloudStatus.SetStatus(CloudService.DescribeSyncError(ex),
                ex.Code is SyncError.InvalidPassphrase or SyncError.PassphraseRequired ? StatusKind.Warning : StatusKind.Error);
        }
        catch (OperationCanceledException)
        {
            CloudStatus.SetStatus(Loc.Get("CloudCallCancelled"), StatusKind.Warning);
        }
        catch (Exception ex)
        {
            CloudStatus.SetStatus(Loc.Format("CloudCallFailedFormat", ex.Message), StatusKind.Error);
        }
        finally
        {
            EndOperation();
        }
    }

    private void ReportSyncOutcome(SyncOutcome outcome)
    {
        string text = CloudService.DescribeSyncOutcome(outcome);
        if (!outcome.StateSaved) text = text + " " + Loc.Get("CloudStateSaveFailed");
        StatusKind kind = outcome.Kind == SyncOutcomeKind.UpToDate ? StatusKind.Info : StatusKind.Success;
        CloudStatus.SetStatus(text, kind);
        _hasCachedKey = true;
        UpdateSyncChip();
        UpdatePassButton();
        AppState.SetStatus(text, kind);
    }

    private bool TryPromptPassphrase(bool remoteExists, out string? passphrase)
    {
        passphrase = null;
        var options = new DialogOptions
        {
            Title = remoteExists ? Loc.Get("CloudJoinTitle") : Loc.Get("CloudSetupPassTitle"),
            Message = remoteExists ? Loc.Get("CloudJoinMessage") : Loc.Get("CloudSetupPassMessage"),
            Kind = DialogKind.Question,
            PrimaryText = Loc.Get("CommonContinue"),
            SecondaryText = Loc.Get("CommonCancel")
        };
        options.Fields.Add(new DialogField
        {
            Label = Loc.Get("CloudSyncPassphrase"),
            IsPassword = true,
            MinLength = SyncCrypto.MinPassphraseLength,
            Hint = Loc.Get("CloudPassphraseHint")
        });
        if (!remoteExists)
        {
            options.Fields.Add(new DialogField
            {
                Label = Loc.Get("CloudSyncPassphraseConfirm"),
                IsPassword = true,
                MustMatchPrevious = true
            });
        }
        DialogOutcome outcome = Dialogs.Show(this, options);
        if (!outcome.Confirmed || outcome.Values.Count == 0) return false;
        passphrase = outcome.Values[0];
        return true;
    }

    private async void BtnPassphrase_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (!CloudService.IsSignedIn)
        {
            CloudStatus.SetStatus(Loc.Get("CloudNeedSignIn"), StatusKind.Warning);
            return;
        }
        if (!_hasCachedKey)
        {
            await RunSyncFlowAsync();
            return;
        }
        var options = new DialogOptions
        {
            Title = Loc.Get("CloudChangePassTitle"),
            Message = Loc.Get("CloudChangePassMessage"),
            Kind = DialogKind.Question,
            PrimaryText = Loc.Get("CommonSave"),
            SecondaryText = Loc.Get("CommonCancel")
        };
        options.Fields.Add(new DialogField { Label = Loc.Get("CloudSyncOldPassphrase"), IsPassword = true });
        options.Fields.Add(new DialogField
        {
            Label = Loc.Get("CloudSyncNewPassphrase"),
            IsPassword = true,
            MinLength = SyncCrypto.MinPassphraseLength,
            Hint = Loc.Get("CloudPassphraseHint")
        });
        options.Fields.Add(new DialogField { Label = Loc.Get("CloudSyncPassphraseConfirm"), IsPassword = true, MustMatchPrevious = true });
        DialogOutcome entered = Dialogs.Show(this, options);
        if (!entered.Confirmed || entered.Values.Count < 2) return;
        CancellationToken token = BeginOperation();
        try
        {
            await CloudService.ChangePassphraseAsync(entered.Values[0], entered.Values[1], token);
            CloudStatus.SetStatus(Loc.Get("CloudPassChanged"), StatusKind.Success);
            _hasCachedKey = true;
            UpdateSyncChip();
            UpdatePassButton();
        }
        catch (SyncException ex)
        {
            CloudStatus.SetStatus(CloudService.DescribeSyncError(ex), ex.Code == SyncError.InvalidPassphrase ? StatusKind.Warning : StatusKind.Error);
        }
        catch (OperationCanceledException)
        {
            CloudStatus.SetStatus(Loc.Get("CloudCallCancelled"), StatusKind.Warning);
        }
        catch (Exception ex)
        {
            CloudStatus.SetStatus(Loc.Format("CloudCallFailedFormat", ex.Message), StatusKind.Error);
        }
        finally
        {
            EndOperation();
        }
    }

    private void BtnForget_Click(object sender, RoutedEventArgs e)
    {
        if (!Dialogs.Confirm(this, Loc.Get("CloudTitle"), Loc.Get("CloudSyncForgetConfirm"), DialogKind.Warning, danger: true))
            return;
        CloudService.ForgetSyncDevice();
        _hasCachedKey = false;
        CloudStatus.SetStatus(Loc.Get("CloudSyncForgotten"), StatusKind.Info);
        RefreshState();
    }

    private void ChkSyncEnabled_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool enabled = ChkSyncEnabled.IsChecked == true;
        if (AppState.Settings.SyncEnabled == enabled) return;
        AppState.Settings.SyncEnabled = enabled;
        AppState.SaveSettings();
        UpdateSyncChip();
        CloudStatus.SetStatus(Loc.Get(enabled ? "CloudSyncEnabledNotice" : "CloudSyncDisabledNotice"), StatusKind.Info);
    }

    private void ChkSyncAuto_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool auto = ChkSyncAuto.IsChecked == true;
        if (AppState.Settings.SyncAuto == auto) return;
        AppState.Settings.SyncAuto = auto;
        AppState.SaveSettings();
        CloudStatus.SetStatus(Loc.Get(auto ? "CloudSyncAutoOn" : "CloudSyncAutoOff"), StatusKind.Info);
    }

    private void AiProviderCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _syncingProvider) return;
        if (AiProviderCombo.SelectedItem is not ChoiceItem item) return;
        if (item.IsAction)
        {
            string previous = AppState.Settings.AiProvider;
            _syncingProvider = true;
            try
            {
                AiProviderCombo.SelectedItem = AiProviderCombo.Items.OfType<ChoiceItem>()
                    .FirstOrDefault(i => !i.IsAction && string.Equals(i.Code, previous, StringComparison.OrdinalIgnoreCase))
                    ?? AiProviderCombo.Items.OfType<ChoiceItem>().FirstOrDefault(i => !i.IsAction);
            }
            finally
            {
                _syncingProvider = false;
            }
            if (item.Code == AddCustomCode)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (IsLoaded) AddCustomProvider();
                }), System.Windows.Threading.DispatcherPriority.Background);
            }
            else if (item.Code == RestoreDefaultsCode) RestoreDefaultProviders();
            return;
        }
        if (string.Equals(AppState.Settings.AiProvider, item.Code, StringComparison.OrdinalIgnoreCase)) return;
        AppState.Settings.AiProvider = item.Code;
        string model;
        if (AiProviders.IsCloud(item.Code))
        {
            model = NormalizeModelFor(item.Code, AiProviders.DefaultModel);
        }
        else
        {
            AppState.Settings.AiModels.TryGetValue(item.Code, out string? remembered);
            model = NormalizeModelFor(item.Code, remembered);
        }
        AppState.Settings.AiByokModel = model;
        AppState.Settings.AiModels[item.Code] = model;
        AppState.SaveSettings();
        RefreshState();
        string hintKey = AiProviders.IsCloud(item.Code)
            ? "CloudAiProviderCloudHint"
            : item.Code == AiProviders.Firebase ? "CloudAiFirebaseHint" : "CloudAiProviderByokHint";
        CloudStatus.SetStatus(Loc.Get(hintKey), StatusKind.Info);
        _ = RefreshModelListAsync(item.Code, force: false, silent: true);
    }

    private void ReloadProviderCombo()
    {
        bool previous = _loading;
        _loading = true;
        try { Populate(); }
        finally { _loading = previous; }
        RefreshState();
    }

    private void CancelModelFetch()
    {
        _modelsRequestId++;
        _modelsLoading = false;
        try { _modelsCts?.Cancel(); _modelsCts?.Dispose(); _modelsCts = null; } catch { }
    }

    private void AddCustomProvider()
    {
        var options = new DialogOptions
        {
            Title = Loc.Get("CloudAiCustomProviderTitle"),
            Message = Loc.Get("CloudAiCustomProviderMessage"),
            Kind = DialogKind.Question,
            PrimaryText = Loc.Get("CommonSave"),
            SecondaryText = Loc.Get("CommonCancel")
        };
        options.Fields.Add(new DialogField
        {
            Label = Loc.Get("CloudAiCustomName"),
            MaxLength = AiCustomProviders.MaxNameChars,
            Hint = Loc.Get("CloudAiCustomNameHint"),
            Validate = value =>
            {
                if (!AiCustomProviders.TryNormalizeName(value, out string name))
                    return Loc.Get("CloudAiCustomNameInvalid");
                foreach (AiCustomProvider existing in AppState.Settings.AiCustomProviders)
                {
                    if (AiCustomProviders.TryNormalizeName(existing.Name, out string existingName) &&
                        string.Equals(existingName, name, StringComparison.OrdinalIgnoreCase))
                        return Loc.Get("CloudAiCustomNameExists");
                }
                return null;
            }
        });
        options.Fields.Add(new DialogField
        {
            Label = Loc.Get("CloudAiCustomBaseUrl"),
            MaxLength = AiCustomProviders.MaxUrlChars,
            Hint = Loc.Get("CloudAiCustomBaseUrlHint"),
            Ltr = true,
            Validate = value => AiCustomProviders.TryNormalizeBaseUrl(value, out _) ? null : Loc.Get("CloudAiCustomBaseUrlInvalid")
        });
        options.Fields.Add(new DialogField
        {
            Label = Loc.Get("CloudAiCustomKey"),
            IsPassword = true,
            Required = false,
            MaxLength = 512,
            Hint = Loc.Get("CloudAiCustomKeyHint"),
            Validate = value => value.Length == 0 || ByokKeyStore.NormalizeKey(value).Length > 0 ? null : Loc.Get("CloudKeyInvalid")
        });
        options.Fields.Add(new DialogField
        {
            Label = Loc.Get("CloudAiCustomModel"),
            MaxLength = 96,
            Hint = Loc.Get("CloudAiCustomModelHint"),
            Ltr = true,
            Validate = value => AiCustomProviders.NormalizeModel(value).Length > 0 ? null : Loc.Get("CloudAiCustomModelInvalid")
        });
        DialogOutcome outcome = Dialogs.Show(this, options);
        if (!outcome.Confirmed || outcome.Values.Count < 4) return;
        if (!AiCustomProviders.TryNormalizeName(outcome.Values[0], out string name) ||
            !AiCustomProviders.TryNormalizeBaseUrl(outcome.Values[1], out string baseUrl))
        {
            CloudStatus.SetStatus(Loc.Get("CloudAiCustomProviderInvalid"), StatusKind.Error);
            return;
        }
        string model = AiCustomProviders.NormalizeModel(outcome.Values[3]);
        if (model.Length == 0)
        {
            CloudStatus.SetStatus(Loc.Get("CloudAiCustomModelInvalid"), StatusKind.Error);
            return;
        }
        string cleanKey = string.Empty;
        if (!string.IsNullOrWhiteSpace(outcome.Values[2]))
        {
            cleanKey = ByokKeyStore.NormalizeKey(outcome.Values[2]);
            if (cleanKey.Length == 0)
            {
                CloudStatus.SetStatus(Loc.Get("CloudKeyInvalid"), StatusKind.Error);
                return;
            }
        }
        if (AppState.Settings.AiCustomProviders.Count >= AiCustomProviders.MaxCount)
        {
            CloudStatus.SetStatus(Loc.Format("CloudAiCustomLimitFormat", Loc.Number(AiCustomProviders.MaxCount)), StatusKind.Warning);
            return;
        }
        string id = AiCustomProviders.NewId(AppState.Settings.AiCustomProviders.Select(p => p.Id));
        if (cleanKey.Length > 0 && !ByokKeyStore.Save(id, cleanKey))
        {
            CloudStatus.SetStatus(Loc.Get("CloudKeySaveFailed"), StatusKind.Error);
            return;
        }
        AppState.Settings.AiCustomProviders.Add(new AiCustomProvider { Id = id, Name = name, BaseUrl = baseUrl, Model = model });
        AppState.Settings.AiProvider = id;
        AppState.Settings.AiByokModel = model;
        AppState.Settings.AiModels[id] = model;
        AppState.SaveSettings();
        _modelCache.Remove(id);
        CancelModelFetch();
        ReloadProviderCombo();
        CloudStatus.SetStatus(Loc.Format("CloudAiCustomAddedFormat", name), StatusKind.Success);
        _ = RefreshModelListAsync(id, force: true, silent: true);
    }

    private void RestoreDefaultProviders()
    {
        if (AppState.Settings.AiHiddenProviders.Count == 0) return;
        AppState.Settings.AiHiddenProviders.Clear();
        AppState.SaveSettings();
        ReloadProviderCombo();
        CloudStatus.SetStatus(Loc.Get("CloudAiProvidersRestored"), StatusKind.Info);
    }

    private static string NormalizeModelFor(string provider, string? model)
    {
        string fallback = AiProviders.IsCloud(provider) ? AiProviders.DefaultModel : AiProviders.Resolve(provider).DefaultModel;
        return AiService.NormalizeModel(model, fallback);
    }

    /// <summary>BYOK providers have a /models endpoint; the Google-account and cloud providers do not.</summary>
    private static bool UsesModelList(string provider)
    {
        if (AiProviders.IsCloud(provider)) return false;
        return AiProviders.Resolve(provider).Protocol != AiProtocol.FirebaseAi;
    }

    private void ApplyModelItems(string provider, string currentModel)
    {
        _syncingModel = true;
        try
        {
            _modelItemsProvider = provider;
            if (UsesModelList(provider))
            {
                _modelCache.TryGetValue(provider, out List<string>? models);
                var items = new List<string>();
                if (models is not null) items.AddRange(models);
                if (!items.Contains(currentModel, StringComparer.OrdinalIgnoreCase)) items.Insert(0, currentModel);
                AiModelBox.ItemsSource = items;
                AiModelBox.SelectedItem = items.FirstOrDefault(i => string.Equals(i, currentModel, StringComparison.OrdinalIgnoreCase)) ?? items[0];
            }
            else
            {
                AiModelText.Text = currentModel;
            }
        }
        finally
        {
            _syncingModel = false;
        }
    }

    private void UpdateModelControls(string provider)
    {
        bool busy = _busy;
        bool byok = UsesModelList(provider);
        AiModelBox.Visibility = byok ? Visibility.Visible : Visibility.Collapsed;
        BtnRefreshModels.Visibility = byok ? Visibility.Visible : Visibility.Collapsed;
        AiModelText.Visibility = byok ? Visibility.Collapsed : Visibility.Visible;
        AiModelBox.IsEnabled = !busy;
        AiModelText.IsEnabled = !busy;
        bool hasCredentials = !AiProviders.Resolve(provider).RequiresKey || ByokKeyStore.Load(provider) is not null;
        BtnRefreshModels.IsEnabled = byok && !busy && !_modelsLoading && hasCredentials;
    }

    private void AiModelBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _syncingModel) return;
        if (AiModelBox.SelectedItem is not string model) return;
        CommitModel(AppState.Settings.AiProvider, model, showStatus: true);
    }

    private void AiModelText_LostFocus(object sender, RoutedEventArgs e)
    {
        string provider = AppState.Settings.AiProvider;
        string normalized = NormalizeModelFor(provider, AiModelText.Text);
        AiModelText.Text = normalized;
        CommitModel(provider, normalized, showStatus: true);
    }

    private void CommitModel(string provider, string model, bool showStatus)
    {
        string normalized = NormalizeModelFor(provider, model);
        bool changed = AppState.Settings.AiByokModel != normalized ||
                       !AppState.Settings.AiModels.TryGetValue(provider, out string? stored) || stored != normalized;
        if (!changed) return;
        AppState.Settings.AiByokModel = normalized;
        AppState.Settings.AiModels[provider] = normalized;
        AppState.SaveSettings();
        if (showStatus) CloudStatus.SetStatus(Loc.Get("CloudSettingsSaved"), StatusKind.Info);
    }

    /// <summary>
    /// Loads (or re-applies the cached) model list of a BYOK provider. Silent calls (window open,
    /// provider switch, key save) only report failures; the refresh button reports progress too.
    /// </summary>
    private async Task RefreshModelListAsync(string provider, bool force, bool silent)
    {
        if (WindowMemory.IsSuppressed) return; // render/demo/self-test: never touch the network
        if (!UsesModelList(provider)) return;
        AiProviderPreset preset = AiProviders.Resolve(provider);
        bool hasKey = ByokKeyStore.Load(provider) is not null;
        if (preset.RequiresKey && !hasKey)
        {
            if (!silent) CloudStatus.SetStatus(Loc.Get("CloudAiModelsNeedKey"), StatusKind.Info);
            return;
        }
        if (!force && _modelCache.ContainsKey(provider))
        {
            if (provider == AppState.Settings.AiProvider) ApplyModelItems(provider, AppState.Settings.AiByokModel);
            return;
        }
        try { _modelsCts?.Cancel(); _modelsCts?.Dispose(); } catch { }
        _modelsCts = new CancellationTokenSource();
        CancellationToken token = _modelsCts.Token;
        int requestId = ++_modelsRequestId;
        _modelsLoading = true;
        UpdateModelControls(provider);
        if (!silent) CloudStatus.SetStatus(Loc.Get("CloudAiModelsLoading"), StatusKind.Info);
        try
        {
            IReadOnlyList<string> models = await CloudService.ListModelsAsync(provider, token);
            if (token.IsCancellationRequested || requestId != _modelsRequestId || provider != AppState.Settings.AiProvider) return;
            List<string> list = models.ToList();
            _modelCache[provider] = list;
            // A stored model that the provider no longer offers (e.g. the Ollama default llama3.1 is
            // not installed) would fail every request; switch to the first chat-like listed model.
            string? switched = null;
            string currentModel = AppState.Settings.AiByokModel;
            if (!list.Contains(currentModel, StringComparer.OrdinalIgnoreCase))
            {
                switched = AiModelList.PickDefault(currentModel, list, AiProviders.Resolve(provider).DefaultModel);
                if (switched is not null)
                {
                    AppState.Settings.AiByokModel = switched;
                    AppState.Settings.AiModels[provider] = switched;
                    AppState.SaveSettings();
                }
            }
            ApplyModelItems(provider, AppState.Settings.AiByokModel);
            if (!silent) CloudStatus.SetStatus(Loc.Format("CloudAiModelsLoadedFormat", Loc.Number(list.Count)), StatusKind.Success);
            if (switched is not null)
                CloudStatus.SetStatus(Loc.Format("CloudAiModelsModelSwitchedFormat", switched), StatusKind.Info);
        }
        catch (OperationCanceledException)
        {
            if (!silent && requestId == _modelsRequestId) CloudStatus.SetStatus(Loc.Get("CloudCallCancelled"), StatusKind.Warning);
        }
        catch (AiException ex)
        {
            if (requestId == _modelsRequestId)
                CloudStatus.SetStatus(Loc.Format("CloudAiModelsLoadFailedFormat", CloudService.DescribeAiError(ex)), StatusKind.Warning);
        }
        catch (Exception ex)
        {
            if (requestId == _modelsRequestId)
                CloudStatus.SetStatus(Loc.Format("CloudAiModelsLoadFailedFormat", ex.Message), StatusKind.Warning);
        }
        finally
        {
            if (requestId == _modelsRequestId)
            {
                _modelsLoading = false;
                UpdateModelControls(AppState.Settings.AiProvider);
            }
        }
    }

    private async void BtnRefreshModels_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _modelsLoading) return;
        string provider = AppState.Settings.AiProvider;
        if (!UsesModelList(provider)) return;
        await RefreshModelListAsync(provider, force: true, silent: false);
    }

    private void BtnKey_Click(object sender, RoutedEventArgs e)
    {
        string provider = AppState.Settings.AiProvider;
        if (AiProviders.IsCloud(provider))
        {
            CloudStatus.SetStatus(Loc.Get("CloudAiCloudNoKey"), StatusKind.Info);
            return;
        }
        AiProviderPreset preset = AiProviders.Resolve(provider);
        if (!preset.RequiresKey && !preset.IsCustom)
        {
            CloudStatus.SetStatus(Loc.Get("CloudAiNoKeyNeeded"), StatusKind.Info);
            return;
        }
        string providerName = AiProviderText.Name(preset);
        string? key = Dialogs.Prompt(this, Loc.Format("CloudAiKeyDialogTitle", providerName), Loc.Get("CloudAiKeyDialogMessage"),
            Loc.Get("CloudAiKeyLabel"), password: true, hint: Loc.Get("CloudAiKeyDialogHint"), kind: DialogKind.Question,
            primary: Loc.Get("CommonSave"), maxLength: 512);
        if (key is null) return;
        string clean = ByokKeyStore.NormalizeKey(key);
        if (clean.Length == 0)
        {
            CloudStatus.SetStatus(Loc.Get("CloudKeyInvalid"), StatusKind.Error);
            return;
        }
        if (!ByokKeyStore.Save(provider, clean))
        {
            CloudStatus.SetStatus(Loc.Get("CloudKeySaveFailed"), StatusKind.Error);
            return;
        }
        _modelCache.Remove(provider);
        RefreshState();
        CloudStatus.SetStatus(Loc.Get("CloudKeySaved"), StatusKind.Success);
        _ = RefreshModelListAsync(provider, force: true, silent: true);
    }

    private async void BtnTestKey_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        CancellationToken token = BeginOperation();
        CloudStatus.SetStatus(Loc.Get("AiTestingKey"), StatusKind.Info);
        bool refreshModels = false;
        try
        {
            AiResponse response = await CloudService.RunAiAsync(
                new AiRequest(AiTasks.Summarize, "TypeFixer connection test. Reply with a short OK."), token);
            CloudService.AdoptSwitchedAiModel(response);
            CloudStatus.SetStatus(Loc.Format("CloudAiTestOkFormat", response.Model), StatusKind.Success);
            string provider = AppState.Settings.AiProvider;
            refreshModels = UsesModelList(provider) && !_modelCache.ContainsKey(provider);
        }
        catch (AiException ex)
        {
            CloudStatus.SetStatus(CloudService.DescribeAiError(ex), StatusKind.Error);
        }
        catch (OperationCanceledException)
        {
            CloudStatus.SetStatus(Loc.Get("CloudCallCancelled"), StatusKind.Warning);
        }
        catch (Exception ex)
        {
            CloudStatus.SetStatus(Loc.Format("CloudCallFailedFormat", ex.Message), StatusKind.Error);
        }
        finally
        {
            EndOperation();
            if (refreshModels) _ = RefreshModelListAsync(AppState.Settings.AiProvider, force: true, silent: true);
        }
    }

    private void BtnClearKey_Click(object sender, RoutedEventArgs e)
    {
        string provider = AppState.Settings.AiProvider;
        ByokKeyStore.Delete(provider);
        _modelCache.Remove(provider);
        CancelModelFetch();
        ApplyModelItems(provider, AppState.Settings.AiByokModel);
        RefreshState();
        CloudStatus.SetStatus(Loc.Get("CloudKeyRemoved"), StatusKind.Info);
    }

    private void BtnDeleteProvider_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        string provider = AppState.Settings.AiProvider;
        if (AiProviders.IsCloud(provider)) return;
        AiProviderPreset preset = AiProviders.Resolve(provider);
        if (preset.Protocol == AiProtocol.FirebaseAi) return;
        string? next = VisibleProviderIds().FirstOrDefault(id => !string.Equals(id, provider, StringComparison.OrdinalIgnoreCase));
        if (next is null)
        {
            CloudStatus.SetStatus(Loc.Get("CloudAiCannotDeleteLast"), StatusKind.Warning);
            return;
        }
        string name = AiProviderText.Name(preset);
        string message = Loc.Format(preset.IsCustom ? "CloudAiDeleteCustomConfirm" : "CloudAiDeleteProviderConfirm", name);
        if (!Dialogs.Confirm(this, Loc.Get("CloudAiDeleteProviderTitle"), message, DialogKind.Warning,
            primary: Loc.Get("CloudAiDeleteProviderAction"), secondary: Loc.Get("CommonCancel"), danger: true))
            return;
        ByokKeyStore.Delete(provider);
        _modelCache.Remove(provider);
        AppState.Settings.AiModels.Remove(provider);
        if (preset.IsCustom)
        {
            AppState.Settings.AiCustomProviders.RemoveAll(p =>
                string.Equals(p.Id, provider, StringComparison.OrdinalIgnoreCase));
        }
        else if (!AppState.Settings.AiHiddenProviders.Contains(provider, StringComparer.OrdinalIgnoreCase))
        {
            AppState.Settings.AiHiddenProviders.Add(preset.Id);
        }
        // Publish the removal first so the runtime catalog no longer resolves the deleted custom id.
        AppState.SaveSettings();
        AppState.Settings.AiModels.TryGetValue(next, out string? remembered);
        AppState.Settings.AiProvider = next;
        AppState.Settings.AiByokModel = NormalizeModelFor(next, remembered);
        AppState.Settings.AiModels[next] = AppState.Settings.AiByokModel;
        AppState.SaveSettings();
        CancelModelFetch();
        ReloadProviderCombo();
        CloudStatus.SetStatus(Loc.Format("CloudAiProviderDeletedFormat", name), StatusKind.Info);
        _ = RefreshModelListAsync(next, force: false, silent: true);
    }

    private void ChkAiConsent_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool consent = ChkAiConsent.IsChecked == true;
        AppState.Settings.AiConsentVersion = consent ? AppSettings.CurrentAiConsentVersion : 0;
        AppState.SaveSettings();
        CloudStatus.SetStatus(Loc.Get(consent ? "CloudAiConsentSaved" : "CloudAiConsentRevoked"), StatusKind.Info);
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
