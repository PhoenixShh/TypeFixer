using System.Windows;
using System.Windows.Input;
using TypeFlow.App.Controls;
using TypeFlow.App.Localization;
using TypeFlow.App.Services;
using TypeFlow.Core;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MessageBox = System.Windows.MessageBox;

namespace TypeFlow.App;

public partial class SnippetsWindow : ChromeWindow
{
    private readonly bool _pickMode;

    public string SelectedText { get; private set; } = string.Empty;

    public SnippetsWindow(bool pickMode)
    {
        InitializeComponent();
        EnableWindowMemory(WindowMemory.SnippetsKey);
        EnableContentAutoFit();
        _pickMode = pickMode;
        SnippetList.ItemContainerStyle = (Style)FindResource("DarkListItem");
        SnippetList.SelectionChanged += (_, _) => UpdateButtons();
        HintText.Text = Loc.Get(pickMode ? "SnippetsPickHint" : "SnippetsManageHint");
        if (!pickMode) BtnInsert.Visibility = Visibility.Collapsed;
        Loaded += (_, _) =>
        {
            AppState.SnippetsChanged += OnSnippetsChanged;
            RefreshList();
            if (SnippetList.Items.Count > 0) SnippetList.SelectedIndex = 0;
            SnippetList.Focus();
        };
        Closed += (_, _) => AppState.SnippetsChanged -= OnSnippetsChanged;
    }

    private void OnSnippetsChanged() => Dispatcher.BeginInvoke(() =>
    {
        if (!IsLoaded) return;
        int selected = SnippetList.SelectedIndex;
        RefreshList();
        if (SnippetList.Items.Count > 0)
            SnippetList.SelectedIndex = Math.Min(Math.Max(selected, 0), SnippetList.Items.Count - 1);
        UpdateButtons();
    });

    private void RefreshList()
    {
        SnippetList.Items.Clear();
        foreach (string item in AppState.Snippets.Items)
        {
            string display = SnippetStore.Expand(item).Replace("\r\n", " ⏎ ").Replace("\n", " ⏎ ");
            if (display.Length > 140) display = display[..140] + "…";
            SnippetList.Items.Add(display);
        }
        EmptyText.Visibility = SnippetList.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        bool hasSelection = SnippetList.SelectedIndex >= 0 && SnippetList.SelectedIndex < AppState.Snippets.Items.Count;
        BtnEdit.IsEnabled = hasSelection;
        BtnDelete.IsEnabled = hasSelection;
    }

    private void InsertSelected()
    {
        if (!_pickMode) return;
        int index = SnippetList.SelectedIndex;
        if (index < 0 || index >= AppState.Snippets.Items.Count) return;
        SelectedText = SnippetStore.Expand(AppState.Snippets.Items[index]);
        DialogResult = true;
        Close();
    }

    private void SnippetList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => InsertSelected();

    private void SnippetList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) InsertSelected();
        else if (e.Key == Key.Delete) Delete_Click(sender, e);
        else if (e.Key == Key.Escape) Close();
    }

    private void Insert_Click(object sender, RoutedEventArgs e) => InsertSelected();

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SnippetEditWindow(Loc.Get("AddSnippetTitle"), string.Empty) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        if (AppState.Snippets.Add(dialog.ResultText))
        {
            AppState.RaiseSnippetsChanged();
            RefreshList();
            SnippetList.SelectedIndex = SnippetList.Items.Count - 1;
            UpdateButtons();
        }
        else
        {
            string message = AppState.Snippets.LastSaveFailed ? Loc.Get("MsgSnippetSaveFailed") : Loc.Get("MsgSnippetFullOrEmpty");
            Dialogs.Info(this, Loc.Get("AppName"), message, AppState.Snippets.LastSaveFailed ? DialogKind.Error : DialogKind.Warning);
        }
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        int index = SnippetList.SelectedIndex;
        if (index < 0 || index >= AppState.Snippets.Items.Count) return;
        var dialog = new SnippetEditWindow(Loc.Get("EditSnippetTitle"), SnippetStore.Expand(AppState.Snippets.Items[index])) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        if (AppState.Snippets.Update(index, dialog.ResultText))
        {
            AppState.RaiseSnippetsChanged();
            RefreshList();
            SnippetList.SelectedIndex = Math.Min(index, SnippetList.Items.Count - 1);
            UpdateButtons();
        }
        else if (AppState.Snippets.LastSaveFailed)
        {
            Dialogs.Info(this, Loc.Get("AppName"), Loc.Get("MsgSnippetSaveFailed"), DialogKind.Error);
            RefreshList();
            if (SnippetList.Items.Count > 0) SnippetList.SelectedIndex = Math.Min(index, SnippetList.Items.Count - 1);
        }
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        int index = SnippetList.SelectedIndex;
        if (index < 0 || index >= AppState.Snippets.Items.Count) return;
        if (!Dialogs.Confirm(this, Loc.Get("AppName"), Loc.Get("MsgDeleteSnippet"), DialogKind.Warning, danger: true)) return;
        AppState.Snippets.RemoveAt(index);
        if (AppState.Snippets.LastSaveFailed)
            Dialogs.Info(this, Loc.Get("AppName"), Loc.Get("MsgSnippetSaveFailed"), DialogKind.Error);
        else
            AppState.RaiseSnippetsChanged();
        RefreshList();
        if (SnippetList.Items.Count > 0) SnippetList.SelectedIndex = Math.Min(index, SnippetList.Items.Count - 1);
        UpdateButtons();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
