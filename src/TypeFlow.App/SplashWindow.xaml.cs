using System.Windows;
using TypeFlow.App.Localization;

namespace TypeFlow.App;

public partial class SplashWindow : Window
{
    public SplashWindow()
    {
        InitializeComponent();
        FlowDirection = Loc.FlowDirection;
    }
}
