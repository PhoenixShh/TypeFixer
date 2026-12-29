using System.IO;
using System.Security.Cryptography;
using System.Windows;
using TypeFlow.App.Controls;
using TypeFlow.App.Localization;
using TypeFlow.App.Services;
using TypeFlow.Core;
using MessageBox = System.Windows.MessageBox;

namespace TypeFlow.App;

public partial class UpdateWindow : ChromeWindow
{
    private sealed class ChoiceItem
    {
        public string Code { get; init; } = "";
        public string Name { get; init; } = "";
        public override string ToString() => Name;
    }

    private UpdateManifest? _manifest;
    private bool _updateAvailable;
    private UpdateDownloadedFile? _downloaded;
    private bool _downloadedPortable;
    private AuthenticodeResult? _auth;
    private CancellationTokenSource? _cts;
    private bool _busy;
    private bool _suppressAssetChange;

    public UpdateWindow()
    {
        InitializeComponent();
        EnableWindowMemory(WindowMemory.UpdateKey);
        EnableContentAutoFit();
        AssetCombo.ItemContainerStyle = (Style)FindResource("DarkComboItem");
        RefreshHeader();
        UpdateStatus.SetStatus(Loc.Get("Ready"), StatusKind.Info);
        Loc.LanguageChanged += OnLanguageChanged;
        Closing += (_, _) => { try { _cts?.Cancel(); _cts?.Dispose(); } catch { } };
        Closed += (_, _) => Loc.LanguageChanged -= OnLanguageChanged;
    }

    public void LoadDemo()
    {
        ReleaseCard.Visibility = Visibility.Visible;
        ReleaseHeadline.Text = Loc.Format("UpdateAvailableFormat", "1.4.0");
        ReleasePublished.Text = Loc.Format("UpdatePublishedFormat", "2026-12-24");
        NotesBox.Text = Loc.Get("UpdateNoNotes");
        AssetCombo.ItemsSource = new List<ChoiceItem>
        {
            new() { Code = "installer", Name = Loc.Get("UpdateAssetInstallerOption") },
            new() { Code = "portable", Name = Loc.Get("UpdateAssetPortableOption") }
        };
        AssetCombo.SelectedIndex = 0;
        DownloadProgress.Value = 100;
        DownloadText.Text = Loc.Get("UpdateDownloaded");
        AuthText.Text = Loc.Get("UpdateAuthNotSigned");
        BtnDownload.IsEnabled = false;
        BtnShowFile.IsEnabled = true;
        BtnRun.IsEnabled = true;
        UpdateStatus.SetStatus(Loc.Get("UpdateVerifySignatureOk"), StatusKind.Neutral);
    }

    private void RefreshHeader()
    {
        CurrentText.Text = Loc.Format("UpdateCurrentVersion", AppInfo.Version);
        BtnCheck.IsEnabled = UpdateUrlPolicy.IsValidRepository(UpdateConfig.Repository);
    }

    private void OnLanguageChanged() => Dispatcher.BeginInvoke(() =>
    {
        if (!IsLoaded) return;
        RefreshHeader();
        if (_manifest is not null) PopulateRelease(_manifest, _manifest.Version, _updateAvailable);
    });

    private async void BtnCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        string repo = UpdateConfig.Repository;
        if (!UpdateUrlPolicy.IsValidRepository(repo))
        {
            UpdateStatus.SetStatus(Loc.Get("UpdateErrorInvalidRepo"), StatusKind.Error);
            return;
        }

        _busy = true;
        BtnCheck.IsEnabled = false;
        CheckProgress.Visibility = Visibility.Visible;
        UpdateStatus.SetStatus(Loc.Get("UpdateChecking"), StatusKind.Neutral);
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        try
        {
            using var client = new UpdateClient(repo, AppInfo.Version);
            UpdateCheckResult result = await client.CheckAsync(AppInfo.Version, _cts.Token);
            _manifest = result.Manifest;
            _downloaded = null;
            _auth = null;
            PopulateRelease(result.Manifest, result.LatestVersion.ToString(), result.UpdateAvailable);
            UpdateStatus.SetStatus(result.UpdateAvailable
                ? Loc.Format("UpdateAvailableFormat", result.LatestVersion.ToString())
                : Loc.Get("UpdateUpToDate"), StatusKind.Success);
        }
        catch (UpdateException ex)
        {
            UpdateStatus.SetStatus(ErrorText(ex), StatusKind.Error);
        }
        catch (Exception ex)
        {
            UpdateStatus.SetStatus(Loc.Format("UpdateErrorFormat", ex.Message), StatusKind.Error);
        }
        finally
        {
            _busy = false;
            CheckProgress.Visibility = Visibility.Collapsed;
            BtnCheck.IsEnabled = UpdateUrlPolicy.IsValidRepository(UpdateConfig.Repository);
        }
    }

    private void PopulateRelease(UpdateManifest manifest, string latestVersion, bool available = true)
    {
        _updateAvailable = available;
        ReleaseCard.Visibility = Visibility.Visible;
        ReleaseHeadline.Text = available
            ? Loc.Format("UpdateAvailableFormat", latestVersion)
            : Loc.Get("UpdateUpToDate");
        ReleasePublished.Text = Loc.Format("UpdatePublishedFormat",
            string.IsNullOrWhiteSpace(manifest.PublishedAt) ? "—" : manifest.PublishedAt);
        NotesBox.Text = string.IsNullOrWhiteSpace(manifest.Notes) ? Loc.Get("UpdateNoNotes") : manifest.Notes;
        _suppressAssetChange = true;
        var items = new List<ChoiceItem>
        {
            new() { Code = "installer", Name = Loc.Get("UpdateAssetInstallerOption") },
            new() { Code = "portable", Name = Loc.Get("UpdateAssetPortableOption") }
        };
        AssetCombo.ItemsSource = items;
        AssetCombo.SelectedIndex = 0;
        _suppressAssetChange = false;
        BtnDownload.IsEnabled = available;
        BtnRun.IsEnabled = false;
        BtnShowFile.IsEnabled = false;
        DownloadProgress.Value = 0;
        DownloadText.Text = string.Empty;
        AuthText.Text = string.Empty;
        PortableHint.Visibility = Visibility.Collapsed;
        RequestAutoFit();
    }

    private bool SelectedPortable => (AssetCombo.SelectedItem as ChoiceItem)?.Code == "portable";

    private void AssetCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => OnAssetChanged();

    private void OnAssetChanged()
    {
        if (_suppressAssetChange) return;
        bool portable = SelectedPortable;
        if (_downloaded is not null)
        {
            bool matches = _downloadedPortable == portable;
            BtnShowFile.IsEnabled = matches;
            BtnRun.IsEnabled = matches && !portable && _auth?.Status != AuthenticodeStatus.Invalid;
            DownloadText.Text = matches ? Loc.Get("UpdateDownloaded") : string.Empty;
            AuthText.Text = matches
                ? (portable
                    ? Loc.Get("UpdateVerifySignatureOk") + " " + Loc.Get("UpdatePortableHint")
                    : _auth is null ? Loc.Get("UpdateAuthUnknown") : AuthTextFor(_auth))
                : string.Empty;
        }
        PortableHint.Visibility = portable ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void BtnDownload_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _manifest is null) return;
        bool portable = SelectedPortable;
        string repo = UpdateConfig.Repository;
        if (!UpdateUrlPolicy.IsValidRepository(repo)) return;

        _busy = true;
        SetDownloadBusy(true);
        DownloadProgress.Value = 0;
        DownloadText.Text = Loc.Format("UpdateDownloadingFormat", "0%", FormatSize((SelectedPortable ? _manifest.Portable?.Size : _manifest.Installer?.Size) ?? 0));
        AuthText.Text = string.Empty;
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        try
        {
            string targetDir = Path.Combine(AppPaths.DataDirectory, "updates", _manifest.Version);
            using var client = new UpdateClient(repo, AppInfo.Version);
            var progress = new Progress<UpdateDownloadProgress>(p =>
            {
                long total = p.Total <= 0 ? 1 : p.Total;
                double percent = Math.Min(100, p.Received * 100.0 / total);
                DownloadProgress.Value = percent;
                DownloadText.Text = Loc.Format("UpdateDownloadingFormat",
                    Loc.Number((long)Math.Round(percent)) + "%", FormatSize(p.Total));
            });
            UpdateDownloadedFile file = await client.DownloadAsync(_manifest, portable, targetDir, progress, _cts.Token);
            _downloaded = file;
            _downloadedPortable = portable;
            DownloadProgress.Value = 100;
            DownloadText.Text = Loc.Get("UpdateDownloaded");
            if (portable)
            {
                _auth = null;
                AuthText.Text = Loc.Get("UpdateVerifySignatureOk") + " " + Loc.Get("UpdatePortableHint");
                BtnRun.IsEnabled = false;
                PortableHint.Visibility = Visibility.Visible;
            }
            else
            {
                _auth = AuthenticodeVerifier.Verify(file.FilePath);
                AuthText.Text = AuthTextFor(_auth);
                BtnRun.IsEnabled = _auth.Status != AuthenticodeStatus.Invalid;
            }
            BtnShowFile.IsEnabled = true;
            UpdateStatus.SetStatus(Loc.Get("UpdateVerifySignatureOk"), StatusKind.Neutral);
        }
        catch (UpdateException ex)
        {
            UpdateStatus.SetStatus(ErrorText(ex), StatusKind.Error);
            DownloadText.Text = string.Empty;
            BtnRun.IsEnabled = false;
            BtnShowFile.IsEnabled = false;
        }
        catch (Exception ex)
        {
            UpdateStatus.SetStatus(Loc.Format("UpdateErrorFormat", ex.Message), StatusKind.Error);
        }
        finally
        {
            _busy = false;
            SetDownloadBusy(false);
        }
    }

    private void SetDownloadBusy(bool busy)
    {
        BtnDownload.IsEnabled = !busy && _manifest is not null;
        BtnRun.IsEnabled = !busy && _downloaded is not null && !_downloadedPortable && _auth?.Status != AuthenticodeStatus.Invalid;
        BtnShowFile.IsEnabled = !busy && _downloaded is not null;
    }

    private void BtnRun_Click(object sender, RoutedEventArgs e)
    {
        if (_downloaded is null || _downloadedPortable || _manifest?.Installer is null) return;
        string path = _downloaded.FilePath;
        if (!File.Exists(path))
        {
            UpdateStatus.SetStatus(Loc.Get("UpdateErrorDownload"), StatusKind.Error);
            return;
        }
        // Keep an exclusive read handle open through verification and launch so the verified file
        // cannot be swapped, modified or deleted in between (TOCTOU).
        FileStream guard;
        try
        {
            guard = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception ex)
        {
            UpdateStatus.SetStatus(Loc.Format("UpdateErrorFormat", ex.Message), StatusKind.Error);
            return;
        }
        using (guard)
        {
            string actualHash;
            try
            {
                actualHash = Convert.ToHexString(SHA256.HashData(guard)).ToLowerInvariant();
            }
            catch (Exception ex)
            {
                UpdateStatus.SetStatus(Loc.Format("UpdateErrorFormat", ex.Message), StatusKind.Error);
                return;
            }
            if (!string.Equals(actualHash, _manifest.Installer.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                UpdateStatus.SetStatus(Loc.Get("UpdateErrorHash"), StatusKind.Error);
                BtnRun.IsEnabled = false;
                return;
            }
            AuthenticodeResult auth = AuthenticodeVerifier.Verify(path);
            _auth = auth;
            AuthText.Text = AuthTextFor(auth);
            if (auth.Status == AuthenticodeStatus.Invalid)
            {
                UpdateStatus.SetStatus(Loc.Get("UpdateAuthInvalid"), StatusKind.Error);
                BtnRun.IsEnabled = false;
                return;
            }
            if (auth.Status != AuthenticodeStatus.Valid &&
                !Dialogs.Confirm(this, Loc.Get("UpdateTitle"), Loc.Get("UpdateUnsignedConfirm"), DialogKind.Warning,
                    primary: Loc.Get("CommonContinue"), secondary: Loc.Get("CommonCancel"), danger: true))
                return;
            OperationRunner.OpenLocalFile(path);
            UpdateStatus.SetStatus(Loc.Get("UpdateRunInstaller"), StatusKind.Neutral);
        }
    }

    private void BtnShowFile_Click(object sender, RoutedEventArgs e)
    {
        if (_downloaded is null) return;
        OperationRunner.OpenFolder(Path.GetDirectoryName(_downloaded.FilePath) ?? "");
    }

    private void BtnRelease_Click(object sender, RoutedEventArgs e)
    {
        if (_manifest is null) return;
        OperationRunner.OpenSafeUrl(_manifest.ReleaseUrl);
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        Close();
    }

    private static string AuthTextFor(AuthenticodeResult auth) => auth.Status switch
    {
        AuthenticodeStatus.Valid => Loc.Format("UpdateAuthValid", auth.Subject ?? auth.Thumbprint ?? ""),
        AuthenticodeStatus.NotSigned => Loc.Get("UpdateAuthNotSigned"),
        AuthenticodeStatus.Untrusted => Loc.Format("UpdateAuthUntrusted", auth.Subject ?? auth.Thumbprint ?? ""),
        AuthenticodeStatus.Invalid => Loc.Get("UpdateAuthInvalid"),
        _ => Loc.Get("UpdateAuthUnknown")
    };

    private static string FormatSize(long bytes)
    {
        double mb = bytes / (1024.0 * 1024.0);
        string text = mb.ToString(mb >= 100 ? "0" : "0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
        return Loc.IsEnglish ? text : Loc.ToPersianDigits(text);
    }

    private static string ErrorText(UpdateException ex) => ex.Code switch
    {
        UpdateError.InvalidRepository => Loc.Get("UpdateErrorInvalidRepo"),
        UpdateError.Network => Loc.Get("UpdateErrorNetwork"),
        UpdateError.InvalidResponse => Loc.Get("UpdateErrorInvalidResponse"),
        UpdateError.InvalidSignature => Loc.Get("UpdateErrorInvalidSignature"),
        UpdateError.InvalidManifest => Loc.Get("UpdateErrorInvalidManifest"),
        UpdateError.DownloadFailed => Loc.Get("UpdateErrorDownload"),
        UpdateError.HashMismatch => Loc.Get("UpdateErrorHash"),
        UpdateError.SizeMismatch => Loc.Get("UpdateErrorSize"),
        UpdateError.Cancelled => Loc.Get("UpdateErrorCancelled"),
        _ => Loc.Format("UpdateErrorFormat", ex.Message)
    };
}
