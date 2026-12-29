using System.Windows;
using TypeFlow.App.Controls;
using TypeFlow.App.Localization;
using TypeFlow.App.Services;
using MessageBox = System.Windows.MessageBox;

namespace TypeFlow.App;

public partial class SnippetEditWindow : ChromeWindow
{
    public string ResultText { get; private set; }

    public SnippetEditWindow(string title, string text)
    {
        InitializeComponent();
        EnableWindowMemory(WindowMemory.SnippetEditKey);
        EnableContentAutoFit();
        Title = title;
        Bar.Title = title;
        ResultText = text;
        TextBox.Text = text;
        Loaded += (_, _) =>
        {
            TextBox.Focus();
            TextBox.CaretIndex = TextBox.Text.Length;
        };
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TextBox.Text))
        {
            Dialogs.Info(this, Loc.Get("AppName"), Loc.Get("MsgSnippetEmpty"), DialogKind.Info);
            return;
        }
        ResultText = TextBox.Text;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
