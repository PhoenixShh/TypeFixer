using System.Windows;
using System.Windows.Controls;
using TypeFlow.App.Controls;
using TypeFlow.App.Localization;
using TypeFlow.Core;

namespace TypeFlow.App;

public partial class HotkeyDialog : ChromeWindow
{
    private sealed class KeyOption
    {
        public int Code { get; init; }
        public string Name { get; init; } = "";
        public override string ToString() => Name;
    }

    public int ResultCombined { get; private set; }
    public bool ResultEnabled { get; private set; }

    public HotkeyDialog(string title, string hint, HotkeySetting current)
    {
        InitializeComponent();
        EnableContentAutoFit();
        OpTitle.Text = title;
        OpHint.Text = hint;
        KeyCombo.ItemContainerStyle = (Style)FindResource("DarkComboItem");
        ChkEnable.IsChecked = current.Enabled;
        for (int vk = 112; vk <= 123; vk++) KeyCombo.Items.Add(new KeyOption { Code = vk, Name = HotkeyCodec.KeyName(vk) });
        for (int vk = 65; vk <= 90; vk++) KeyCombo.Items.Add(new KeyOption { Code = vk, Name = HotkeyCodec.KeyName(vk) });
        for (int vk = 48; vk <= 57; vk++) KeyCombo.Items.Add(new KeyOption { Code = vk, Name = HotkeyCodec.KeyName(vk) });

        ChkShift.IsChecked = (current.Combined & HotkeyCodec.ModShift) != 0;
        ChkCtrl.IsChecked = (current.Combined & HotkeyCodec.ModControl) != 0;
        ChkAlt.IsChecked = (current.Combined & HotkeyCodec.ModAlt) != 0;
        int keyCode = HotkeyCodec.KeyCode(current.Combined);
        KeyOption? selected = KeyCombo.Items.OfType<KeyOption>().FirstOrDefault(k => k.Code == keyCode);
        KeyCombo.SelectedItem = selected ?? KeyCombo.Items[0];

        ChkEnable.Checked += (_, _) => UpdatePreview();
        ChkEnable.Unchecked += (_, _) => UpdatePreview();
        ChkShift.Checked += (_, _) => UpdatePreview();
        ChkShift.Unchecked += (_, _) => UpdatePreview();
        ChkCtrl.Checked += (_, _) => UpdatePreview();
        ChkCtrl.Unchecked += (_, _) => UpdatePreview();
        ChkAlt.Checked += (_, _) => UpdatePreview();
        ChkAlt.Unchecked += (_, _) => UpdatePreview();
        KeyCombo.SelectionChanged += (_, _) => UpdatePreview();
        UpdatePreview();
    }

    private int Compose()
    {
        int key = (KeyCombo.SelectedItem as KeyOption)?.Code ?? 0;
        return HotkeyCodec.Compose(ChkShift.IsChecked == true, ChkCtrl.IsChecked == true, ChkAlt.IsChecked == true, key);
    }

    private void UpdatePreview()
    {
        ResultCombined = Compose();
        Preview.Text = ChkEnable.IsChecked == true ? HotkeyCodec.Format(ResultCombined) : Loc.Get("Disabled");
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        int combined = Compose();
        if (HotkeyCodec.KeyCode(combined) == 0)
        {
            ErrorText.Text = Loc.Get("HotkeyErrorNoKey");
            A11y.Announce(ErrorText);
            return;
        }
        if (ChkEnable.IsChecked == true && ChkShift.IsChecked != true && ChkCtrl.IsChecked != true && ChkAlt.IsChecked != true)
        {
            // The original allows modifier-less F1..F12 keys (F10/F6) but not bare letters/digits.
            int key = HotkeyCodec.KeyCode(combined);
            if (!(key >= 112 && key <= 123))
            {
                ErrorText.Text = Loc.Get("HotkeyErrorModifier");
                A11y.Announce(ErrorText);
                return;
            }
        }
        ResultCombined = combined;
        ResultEnabled = ChkEnable.IsChecked == true;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
