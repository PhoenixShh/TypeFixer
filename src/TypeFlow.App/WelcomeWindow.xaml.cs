using System.Windows;
using TypeFlow.App.Controls;
using TypeFlow.App.Localization;
using TypeFlow.App.Services;

namespace TypeFlow.App;

public partial class WelcomeWindow : ChromeWindow
{
    public WelcomeWindow()
    {
        InitializeComponent();
        EnableContentAutoFit();
        FooterText.Text = Loc.Format("WelcomeFooterFormat",
            Loc.IsEnglish ? AppInfo.Version : Loc.ToPersianDigits(AppInfo.Version));
        ChkStartup.IsChecked = StartupService.IsEnabled();
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        bool wantStartup = ChkStartup.IsChecked == true;
        if (wantStartup != StartupService.IsEnabled())
        {
            if (StartupService.SetEnabled(wantStartup))
                AppState.Settings.RunAtStartup = wantStartup;
        }
        Close();
    }
}
