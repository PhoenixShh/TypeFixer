using System.Drawing;
using System.Windows.Forms;
using TypeFlow.App.Localization;

namespace TypeFlow.App.Services;

/// <summary>Tray icon and context menu (right click) mirroring the original TypeFixer tray menu.</summary>
public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _notify;
    private readonly Icon _icon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _openItem;
    private readonly ToolStripMenuItem _toggleItem;
    private readonly ToolStripMenuItem _settingsItem;
    private readonly ToolStripMenuItem _snippetsItem;
    private readonly ToolStripMenuItem _batchItem;
    private readonly ToolStripMenuItem _ocrItem;
    private readonly ToolStripMenuItem _backupItem;
    private readonly ToolStripMenuItem _updateItem;
    private readonly ToolStripMenuItem _manualItem;
    private readonly ToolStripMenuItem _startupItem;
    private readonly ToolStripMenuItem _helpItem;
    private readonly ToolStripMenuItem _aboutItem;
    private readonly ToolStripMenuItem _exitItem;
    private Font? _menuFont;
    private Font? _openFont;
    private bool _balloonIsUpdate;

    public TrayService()
    {
        _icon = LoadIcon();
        _menu = new ContextMenuStrip();

        _openItem = new ToolStripMenuItem();
        _openItem.Click += (_, _) => ((App)System.Windows.Application.Current).ShowMainWindow();
        _menu.Items.Add(_openItem);

        _toggleItem = new ToolStripMenuItem();
        _toggleItem.Click += (_, _) =>
        {
            AppState.SetEnabled(!AppState.IsEnabled);
            UpdateToggleText();
        };
        _menu.Items.Add(_toggleItem);
        _menu.Items.Add(new ToolStripSeparator());

        _settingsItem = new ToolStripMenuItem();
        _settingsItem.Click += (_, _) => ((App)System.Windows.Application.Current).ShowSettings();
        _menu.Items.Add(_settingsItem);

        _snippetsItem = new ToolStripMenuItem();
        _snippetsItem.Click += (_, _) => ((App)System.Windows.Application.Current).ShowSnippets();
        _menu.Items.Add(_snippetsItem);

        _batchItem = new ToolStripMenuItem();
        _batchItem.Click += (_, _) => ((App)System.Windows.Application.Current).ShowBatch();
        _menu.Items.Add(_batchItem);

        _ocrItem = new ToolStripMenuItem();
        _ocrItem.Click += (_, _) => ((App)System.Windows.Application.Current).ShowOcr();
        _menu.Items.Add(_ocrItem);

        _backupItem = new ToolStripMenuItem();
        _backupItem.Click += (_, _) => ((App)System.Windows.Application.Current).ShowBackup();
        _menu.Items.Add(_backupItem);

        _manualItem = new ToolStripMenuItem();
        _manualItem.Click += (_, _) => ((App)System.Windows.Application.Current).ShowMainWindow();
        _menu.Items.Add(_manualItem);
        _menu.Items.Add(new ToolStripSeparator());

        _startupItem = new ToolStripMenuItem { CheckOnClick = false };
        _startupItem.Click += (_, _) =>
        {
            bool enable = !StartupService.IsEnabled();
            if (StartupService.SetEnabled(enable))
            {
                AppState.Settings.RunAtStartup = enable;
                AppState.SaveSettings();
                _startupItem.Checked = enable;
            }
            else
            {
                Controls.Dialogs.Info(null, Loc.Get("AppName"), Loc.Get("TrayStartupFailed"), Controls.DialogKind.Warning);
            }
        };
        _menu.Items.Add(_startupItem);
        _menu.Items.Add(new ToolStripSeparator());

        _updateItem = new ToolStripMenuItem();
        _updateItem.Click += (_, _) => ((App)System.Windows.Application.Current).ShowUpdate();
        _menu.Items.Add(_updateItem);

        _helpItem = new ToolStripMenuItem();
        _helpItem.Click += (_, _) => ((App)System.Windows.Application.Current).ShowInfo(Loc.Get("InfoHelpTitle"), Loc.Get("HelpText"));
        _menu.Items.Add(_helpItem);

        _aboutItem = new ToolStripMenuItem();
        _aboutItem.Click += (_, _) => ((App)System.Windows.Application.Current).ShowInfo(Loc.Get("InfoAboutTitle"), UiText.AboutText());
        _menu.Items.Add(_aboutItem);

        _exitItem = new ToolStripMenuItem();
        _exitItem.Click += (_, _) => ((App)System.Windows.Application.Current).ExitApp();
        _menu.Items.Add(_exitItem);

        _menu.Opening += (_, _) =>
        {
            UpdateToggleText();
            _startupItem.Checked = StartupService.IsEnabled();
        };

        _notify = new NotifyIcon
        {
            Icon = _icon,
            ContextMenuStrip = _menu,
            Visible = true
        };
        _notify.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                ((App)System.Windows.Application.Current).ShowMainWindow();
        };
        _notify.BalloonTipClicked += (_, _) =>
        {
            if (!_balloonIsUpdate) return;
            _balloonIsUpdate = false;
            ((App)System.Windows.Application.Current).ShowUpdate();
        };
        _notify.BalloonTipClosed += (_, _) => _balloonIsUpdate = false;

        AppState.EnabledChanged += UpdateToggleText;
        Loc.LanguageChanged += ApplyLanguage;
        FontScale.ScaleChanged += ApplyScale;
        ApplyLanguage();
        ApplyScale();
        UpdateToggleText();
    }

    private void ApplyLanguage()
    {
        try
        {
            _menu.RightToLeft = Loc.IsRtl ? System.Windows.Forms.RightToLeft.Yes : System.Windows.Forms.RightToLeft.No;
            _openItem.Text = Loc.Get("TrayOpen");
            _settingsItem.Text = Loc.Get("TraySettings");
            _snippetsItem.Text = Loc.Get("TraySnippets");
            _batchItem.Text = Loc.Get("TrayBatch");
            _ocrItem.Text = Loc.Get("TrayOcr");
            _backupItem.Text = Loc.Get("TrayBackup");
            _updateItem.Text = Loc.Get("TrayUpdate");
            _manualItem.Text = Loc.Get("TrayManual");
            _startupItem.Text = Loc.Get("TrayStartup");
            _helpItem.Text = Loc.Get("TrayHelp");
            _aboutItem.Text = Loc.Get("TrayAbout");
            _exitItem.Text = Loc.Get("TrayExit");
            _notify.Text = Loc.Format("TrayTooltipFormat", AppInfo.Version);
            UpdateToggleText();
        }
        catch { }
    }

    private void ApplyScale()
    {
        try
        {
            float size = (float)Math.Clamp(9.0 * FontScale.Current, 8.0, 13.0);
            var menuFont = new Font("Tahoma", size);
            var openFont = new Font(menuFont, System.Drawing.FontStyle.Bold);
            _menu.Font = menuFont;
            _openItem.Font = openFont;
            Font? oldMenu = _menuFont;
            Font? oldOpen = _openFont;
            _menuFont = menuFont;
            _openFont = openFont;
            oldMenu?.Dispose();
            oldOpen?.Dispose();
        }
        catch { }
    }

    private void UpdateToggleText()
    {
        try { _toggleItem.Text = Loc.Get(AppState.IsEnabled ? "TrayDisable" : "TrayEnable"); }
        catch { }
    }

    public void ShowBalloon(string title, string text, bool openUpdate = false)
    {
        try
        {
            _balloonIsUpdate = openUpdate;
            _notify.BalloonTipTitle = title;
            _notify.BalloonTipText = text;
            _notify.ShowBalloonTip(3000);
        }
        catch { }
    }

    private static Icon LoadIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/TypeFixer;component/Assets/TypeFixer.ico");
            using Stream? stream = System.Windows.Application.GetResourceStream(uri)?.Stream;
            if (stream is not null) return new Icon(stream);
        }
        catch { }
        return SystemIcons.Application;
    }

    public void Dispose()
    {
        try
        {
            AppState.EnabledChanged -= UpdateToggleText;
            Loc.LanguageChanged -= ApplyLanguage;
            FontScale.ScaleChanged -= ApplyScale;
            _notify.Visible = false;
            _notify.Dispose();
            _menu.Dispose();
            _icon.Dispose();
            _menuFont?.Dispose();
            _openFont?.Dispose();
        }
        catch { }
    }
}
