using Microsoft.Win32;
using TypeFlow.App.Controls;
using TypeFlow.App.Localization;
using TypeFlow.App.Services;
using TypeFlow.Core;
using MessageBox = System.Windows.MessageBox;

namespace TypeFlow.App;

public partial class BackupWindow : ChromeWindow
{
    private sealed class ChoiceItem
    {
        public string Code { get; init; } = "";
        public string Name { get; init; } = "";
        public override string ToString() => Name;
    }

    private bool _loading = true;

    public BackupWindow()
    {
        InitializeComponent();
        EnableWindowMemory(WindowMemory.BackupKey);
        EnableContentAutoFit();
        ProtectionCombo.ItemContainerStyle = (Style)FindResource("DarkComboItem");
        Populate();
        _loading = false;
        Loc.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) => Loc.LanguageChanged -= OnLanguageChanged;
    }

    public void LoadDemo()
    {
        BackupStatus.SetStatus(Loc.Get("BackupDone"), StatusKind.Success);
    }

    private void Populate()
    {
        string selected = (ProtectionCombo.SelectedItem as ChoiceItem)?.Code ?? "password";
        ProtectionCombo.ItemsSource = new List<ChoiceItem>
        {
            new() { Code = "password", Name = Loc.Get("BackupProtectionPassword") },
            new() { Code = "dpapi", Name = Loc.Get("BackupProtectionDpapi") }
        };
        ProtectionCombo.SelectedItem = ProtectionCombo.Items.OfType<ChoiceItem>().FirstOrDefault(i => i.Code == selected)
                                       ?? ProtectionCombo.Items.OfType<ChoiceItem>().FirstOrDefault();
        UpdatePasswordState();
    }

    private void OnLanguageChanged() => Dispatcher.BeginInvoke(() =>
    {
        if (!IsLoaded) return;
        bool wasLoading = _loading;
        _loading = true;
        Populate();
        _loading = wasLoading;
    });

    private void ProtectionCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_loading) return;
        UpdatePasswordState();
    }

    private bool IsPassword =>
        (ProtectionCombo.SelectedItem as ChoiceItem)?.Code != "dpapi";

    private void UpdatePasswordState()
    {
        bool enabled = IsPassword;
        PwdBox.IsEnabled = enabled;
        PwdConfirmBox.IsEnabled = enabled;
    }

    private void BtnCreate_Click(object sender, RoutedEventArgs e)
    {
        // The restore prompt trims the typed password (AppDialog), so create must trim it too.
        string password = PwdBox.Password.Trim();
        if (IsPassword)
        {
            if (password.Length < BackupService.MinPasswordLength)
            {
                BackupStatus.SetStatus(Loc.Get("BackupPasswordTooShort"), StatusKind.Error);
                return;
            }
            if (!string.Equals(password, PwdConfirmBox.Password.Trim(), StringComparison.Ordinal))
            {
                BackupStatus.SetStatus(Loc.Get("BackupPasswordMismatch"), StatusKind.Error);
                return;
            }
        }

        var dialog = new SaveFileDialog
        {
            Title = Loc.Get("BackupSaveDialogTitle"),
            Filter = Loc.Get("BackupFilter"),
            DefaultExt = ".tfbak",
            AddExtension = true,
            FileName = "TypeFixer-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmm", System.Globalization.CultureInfo.InvariantCulture) + ".tfbak"
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            BackupProtection protection = IsPassword ? BackupProtection.Password : BackupProtection.Dpapi;
            BackupService.SaveFile(dialog.FileName, AppState.Settings, AppState.Snippets.Items, AppInfo.Version,
                protection, IsPassword ? password : null);
            PwdBox.Clear();
            PwdConfirmBox.Clear();
            BackupStatus.SetStatus(Loc.Get("BackupDone"), StatusKind.Success);
        }
        catch (ArgumentException)
        {
            BackupStatus.SetStatus(Loc.Get("BackupPasswordTooShort"), StatusKind.Error);
        }
        catch (BackupException ex)
        {
            BackupStatus.SetStatus(ErrorText(ex), StatusKind.Error);
        }
        catch (Exception ex)
        {
            BackupStatus.SetStatus(Loc.Get("BackupErrorWrite") + " " + ex.Message, StatusKind.Error);
        }
    }

    private void BtnRestore_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = Loc.Get("BackupOpenDialogTitle"),
            Filter = Loc.Get("BackupFilter"),
            DefaultExt = ".tfbak",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true) return;

        BackupData? data;
        try
        {
            data = BackupService.RestoreFile(dialog.FileName);
        }
        catch (BackupException ex) when (ex.Code == BackupError.PasswordRequired)
        {
            string? password = Dialogs.Prompt(this, Loc.Get("BackupPasswordTitle"), Loc.Get("BackupPasswordPrompt"),
                Loc.Get("BackupPasswordLabel"), password: true, kind: DialogKind.Question, primary: Loc.Get("CommonSave"));
            if (password is null) return;
            try
            {
                data = BackupService.RestoreFile(dialog.FileName, password);
            }
            catch (BackupException inner)
            {
                BackupStatus.SetStatus(ErrorText(inner), StatusKind.Error);
                return;
            }
        }
        catch (BackupException ex)
        {
            BackupStatus.SetStatus(ErrorText(ex), StatusKind.Error);
            return;
        }
        catch (Exception ex)
        {
            BackupStatus.SetStatus(Loc.Format("BackupErrorFormat", ex.Message), StatusKind.Error);
            return;
        }

        if (data is null) return;
        if (!Dialogs.Confirm(this, Loc.Get("BackupTitle"), Loc.Get("BackupRestoreConfirm"), DialogKind.Question))
            return;

        if (AppState.ApplyBackup(data))
            BackupStatus.SetStatus(Loc.Get("BackupRestored"), StatusKind.Success);
        else
            BackupStatus.SetStatus(Loc.Get("BackupErrorWrite"), StatusKind.Error);
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private static string ErrorText(BackupException ex) => ex.Code switch
    {
        BackupError.InvalidFile => Loc.Get("BackupErrorInvalidFile"),
        BackupError.UnsupportedVersion => Loc.Get("BackupErrorUnsupportedVersion"),
        BackupError.PasswordRequired => Loc.Get("BackupErrorPasswordRequired"),
        BackupError.WrongPasswordOrCorrupt => Loc.Get("BackupErrorWrongPassword"),
        BackupError.DpapiUnavailable => Loc.Get("BackupErrorDpapiUnavailable"),
        _ => Loc.Get("BackupErrorWrongPassword")
    };
}
