using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TypeFlow.App.Localization;
using TypeFlow.App.Services;
using TypeFlow.Core;
using Application = System.Windows.Application;

namespace TypeFlow.App;

public partial class App : Application
{
    private const string MutexName = "TypeFixer.SingleInstance.v1";
    private const string ShowWindowEventName = "TypeFixer.ShowMainWindow.v1";

    private Mutex? _mutex;
    private EventWaitHandle? _showWindowEvent;
    private RegisteredWaitHandle? _showWindowWait;
    private TrayService? _tray;
    private HotkeyManager? _hotkeys;
    private DispatcherTimer? _pollTimer;
    private IndicatorsWindow? _indicators;
    private LanguageMarkerWindow? _marker;
    private OcrWindow? _ocrWindow;
    private ClapListenerService? _clap;
    private bool _reallyExit;
    private bool _leftButtonWasDown;
    private string? _renderTarget;
    private string _renderView = "main";
    private int _renderWidth = 1120;
    private int _renderHeight = 720;
    private string? _selfTestPath;
    private string? _renderUiLang;
    private string? _renderTheme;
    private double? _renderFontScale;
    private double? _renderScroll;
    private string? _ocrTestPath;
    private string? _ocrTestLang;
    private string? _ocrTestOut;
    private bool _ocrTestAuto;
    private bool _ocrTestNoWindows;
    private string? _ocrTestEngine;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            string[] args = e.Args;
            bool startupLaunch = StartupService.IsStartupLaunch(args);
            bool renderMode = args.Any(a => a.Equals("--render", StringComparison.OrdinalIgnoreCase));
            _selfTestPath = GetArg(args, "--self-test");
            bool selfTestMode = _selfTestPath is not null;
            _ocrTestPath = GetArg(args, "--ocr-test");
            _ocrTestLang = GetArg(args, "--ocr-lang");
            _ocrTestOut = GetArg(args, "--ocr-out");
            _ocrTestAuto = args.Contains("--ocr-auto", StringComparer.OrdinalIgnoreCase);
            _ocrTestNoWindows = args.Contains("--ocr-no-windows", StringComparer.OrdinalIgnoreCase);
            _ocrTestEngine = GetArg(args, "--ocr-engine");
            bool ocrTestMode = _ocrTestPath is not null;
            WindowMemory.IsSuppressed = renderMode || selfTestMode || ocrTestMode;
            string? dataDir = GetArg(args, "--data");
            bool portable = args.Contains("--portable", StringComparer.OrdinalIgnoreCase)
                            || File.Exists(Path.Combine(AppContext.BaseDirectory, "TypeFixer.portable"));
            if (renderMode && dataDir is null)
                dataDir = Path.Combine(Path.GetTempPath(), "TypeFixerRenderData");

            if (!string.IsNullOrWhiteSpace(dataDir)) AppPaths.DataOverride = dataDir;
            else if (portable) AppPaths.DataOverride = Path.Combine(AppContext.BaseDirectory, "data");

            if (renderMode)
            {
                _renderTarget = GetArg(args, "--render");
                _renderView = (GetArg(args, "--view") ?? "main").ToLowerInvariant();
                if (int.TryParse(GetArg(args, "--width"), out int w) && w > 200) _renderWidth = w;
                if (int.TryParse(GetArg(args, "--height"), out int h) && h > 200) _renderHeight = h;
                _renderUiLang = GetArg(args, "--ui-lang");
                _renderTheme = GetArg(args, "--theme");
                if (double.TryParse(GetArg(args, "--font-scale"), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double renderScale))
                    _renderFontScale = renderScale;
                if (double.TryParse(GetArg(args, "--scroll"), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double renderScroll))
                    _renderScroll = Math.Clamp(renderScroll, 0, 1);
            }
            else if (!selfTestMode && !ocrTestMode)
            {
                _mutex = new Mutex(true, MutexName, out bool createdNew);
                if (!createdNew)
                {
                    // A manual second launch brings the existing window to the front. A duplicate
                    // Windows-startup launch stays silent because the first instance already owns
                    // the tray icon and background features.
                    if (startupLaunch)
                    {
                        Shutdown(0);
                        return;
                    }
                    if (TrySignalShowMainWindow())
                    {
                        Shutdown(0);
                        return;
                    }
                    string uiLanguage = "fa";
                    try { uiLanguage = new SettingsStore().Load().UiLanguage; } catch { }
                    Loc.Apply(uiLanguage);
                    Controls.Dialogs.Info(null, Loc.Get("AppName"), Loc.Get("AppAlreadyRunning"), Controls.DialogKind.Info);
                    Shutdown(0);
                    return;
                }
                _showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);
                _showWindowWait = ThreadPool.RegisterWaitForSingleObject(
                    _showWindowEvent,
                    (_, timedOut) =>
                    {
                        if (timedOut || _reallyExit) return;
                        Dispatcher.BeginInvoke(new Action(ShowMainWindow));
                    },
                    null,
                    Timeout.Infinite,
                    executeOnlyOnce: false);
            }

            AppState.Initialize(dataDir, portable);
            ThemeService.Apply(AppState.Settings.Theme);
            Loc.Apply(AppState.Settings.UiLanguage);
            FontScale.Apply(AppState.Settings.FontScale);
            if (renderMode)
            {
                if (!string.IsNullOrWhiteSpace(_renderUiLang))
                {
                    AppState.Settings.UiLanguage = _renderUiLang.Trim().ToLowerInvariant() == "en" ? "en" : "fa";
                    Loc.Apply(AppState.Settings.UiLanguage);
                }
                if (!string.IsNullOrWhiteSpace(_renderTheme))
                {
                    AppState.Settings.Theme = ThemeService.Normalize(_renderTheme);
                    ThemeService.Apply(AppState.Settings.Theme);
                }
                if (_renderFontScale is double scale)
                {
                    AppState.Settings.FontScale = AppSettings.NormalizeFontScale(scale);
                    FontScale.Apply(AppState.Settings.FontScale);
                }
            }

            if (renderMode)
            {
                RunRenderMode();
                return;
            }

            if (selfTestMode)
            {
                _ = RunSelfTestAsync(_selfTestPath!);
                return;
            }

            if (ocrTestMode)
            {
                _ = RunOcrTestAsync();
                return;
            }

            // First run: choose a sensible secondary language from the installed Windows input layouts.
            StartupService.NormalizeCurrentEntry();
            if (AppState.Settings.IsFirstTimeUsage)
            {
                int detected = DetectSecondaryLanguage();
                if (detected != 0)
                {
                    AppState.Settings.SecondaryLang = detected;
                    AppState.Settings.IgnoreUpperCase = detected is 1065 or 1025;
                }
            }

            CloudService.Initialize();
            _hotkeys = new HotkeyManager();
            _tray = new TrayService();

            AppState.SettingsChanged += OnSettingsChanged;
            AppState.EnabledChanged += OnEnabledChanged;
            var main = new MainWindow();
            MainWindow = main;
            // Apply after MainWindow exists so registration failures are visible in the status bar.
            _hotkeys.Apply();

            StartPollTimer();
            ApplyTriggers();

            bool splash = !startupLaunch && AppState.Settings.ShowSplash && !AppState.Settings.IsFirstTimeUsage;
            if (splash) ShowSplash(1500);

            if (!startupLaunch) main.Show();
            _ = Task.Run(() =>
            {
                try { KeyboardMaps.Preload(); }
                catch { }
                Dispatcher.BeginInvoke(new Action(AppState.ValidateSecondaryLanguage));
            });
            if (AppState.Settings.IsFirstTimeUsage && !startupLaunch)
            {
                var welcome = new WelcomeWindow { Owner = main };
                welcome.ShowDialog();
                if (_reallyExit) return;
                AppState.Settings.IsFirstTimeUsage = false;
                AppState.SaveSettings();
            }
            if (AppState.Settings.AutoCheckUpdates &&
                UpdateUrlPolicy.IsValidRepository(UpdateConfig.Repository))
            {
                _ = CheckUpdatesInBackgroundAsync(UpdateConfig.Repository);
            }
        }
        catch (Exception ex)
        {
            Controls.Dialogs.Info(null, Loc.Get("AppName"), Loc.Format("AppStartupError", ex.Message), Controls.DialogKind.Error);
            Shutdown(1);
        }
    }

    private static bool TrySignalShowMainWindow()
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(ShowWindowEventName, out EventWaitHandle? handle) || handle is null) return false;
            using (handle) handle.Set();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? GetArg(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        return null;
    }

    private static int DetectSecondaryLanguage()
    {
        try
        {
            foreach (System.Windows.Forms.InputLanguage lang in System.Windows.Forms.InputLanguage.InstalledInputLanguages)
            {
                int lcid = lang.Culture.LCID;
                if (LanguageCatalog.IsSupportedSecondary(lcid)) return lcid;
            }
        }
        catch { }
        return LanguageCatalog.DefaultSecondaryLcid;
    }

    private void OnSettingsChanged()
    {
        if (_reallyExit) return;
        if (!string.Equals(ThemeService.Current, AppState.Settings.Theme, StringComparison.OrdinalIgnoreCase))
            ThemeService.Apply(AppState.Settings.Theme);
        if (!string.Equals(Loc.Current, AppState.Settings.UiLanguage, StringComparison.OrdinalIgnoreCase))
            Loc.Apply(AppState.Settings.UiLanguage);
        if (Math.Abs(FontScale.Current - AppState.Settings.FontScale) > 0.001)
            FontScale.Apply(AppState.Settings.FontScale);
        _hotkeys?.Apply();
        ApplyTriggers();
        UpdateIndicatorsVisibility();
    }

    private void OnEnabledChanged()
    {
        if (_indicators is not null) _indicators.RefreshState();
    }

    private void ApplyTriggers()
    {
        if (_reallyExit) return;
        if (_pollTimer is not null) _pollTimer.IsEnabled = AppState.Settings.IsMouseEnable || AppState.Settings.ShowLanguageMarker;
        UpdateIndicatorsVisibility();
        ApplyClap();
    }

    private void UpdateIndicatorsVisibility()
    {
        if (_reallyExit) return;
        if (AppState.Settings.ShowIndicatorsBar)
        {
            if (_indicators is null)
            {
                _indicators = new IndicatorsWindow();
                _indicators.Closed += (_, _) => _indicators = null;
            }
            if (!_indicators.IsVisible) _indicators.Show();
        }
        else if (_indicators is not null)
        {
            _indicators.Close();
            _indicators = null;
        }
    }

    private void ApplyClap()
    {
        if (_reallyExit) return;
        if (AppState.Settings.IsClapsEnable)
        {
            if (_clap is null)
            {
                _clap = new ClapListenerService();
                _clap.ClapDetected += () => Dispatcher.BeginInvoke(() => OperationRunner.RunFromHotkey(AppState.Settings.ClapsOperation));
                _clap.CaptureFailed += () => Dispatcher.BeginInvoke(() => AppState.SetStatus(Loc.Get("ClapNoMic"), TypeFlow.App.Controls.StatusKind.Warning));
            }
            _clap.Configure(AppState.Settings.ClapSensitivity / 100.0, AppState.Settings.ClapMaxGapMs);
            var started = _clap.Start();
            if (!started.Ok) AppState.SetStatus(started.Message);
        }
        else if (_clap is not null)
        {
            _clap.Stop();
            _clap.Dispose();
            _clap = null;
        }
    }

    private void StartPollTimer()
    {
        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _pollTimer.Tick += (_, _) => PollInput();
        _pollTimer.IsEnabled = true;
    }

    private void PollInput()
    {
        try
        {
            if (AppState.IsEnabled && AppState.Settings.IsMouseEnable)
            {
                short middle = Native.GetAsyncKeyState(Native.VkMButton);
                if ((middle & 1) != 0 && AppState.Settings.MiddleMouseOperation != Operation.None)
                    OperationRunner.RunFromHotkey(AppState.Settings.MiddleMouseOperation);
            }

            short left = Native.GetAsyncKeyState(Native.VkLButton);
            bool down = (left & 0x8000) != 0;
            bool released = _leftButtonWasDown && !down;
            _leftButtonWasDown = down;
            if (released && AppState.Settings.ShowLanguageMarker && AppState.IsEnabled)
            {
                IntPtr fg = Native.GetForegroundWindow();
                if (fg != IntPtr.Zero && !IsOwnProcessWindow(fg)) ShowLanguageMarker();
            }
        }
        catch { }
    }

    private static bool IsOwnProcessWindow(IntPtr hwnd)
    {
        Native.GetWindowThreadProcessId(hwnd, out uint pid);
        return pid == (uint)Environment.ProcessId;
    }

    private void ShowLanguageMarker()
    {
        try
        {
            var info = new Native.GUITHREADINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.GUITHREADINFO>() };
            if (!Native.GetGUIThreadInfo(0, ref info) || info.hwndCaret == IntPtr.Zero) return;
            var point = new Native.POINT { X = info.rcCaret.Left, Y = info.rcCaret.Bottom };
            Native.ClientToScreen(info.hwndCaret, ref point);
            int lcid = Native.ActiveLayoutLcid(Native.GetForegroundWindow());
            if (lcid == 0) return;
            string code;
            try { code = System.Globalization.CultureInfo.GetCultureInfo(lcid).TwoLetterISOLanguageName.ToUpperInvariant(); }
            catch { code = lcid.ToString("X4", System.Globalization.CultureInfo.InvariantCulture); }
            bool caps = (Native.GetAsyncKeyState(0x14) & 1) != 0 || Console.CapsLock;
            _marker ??= new LanguageMarkerWindow();
            _marker.ShowAt(code, caps, point.X, point.Y);
        }
        catch { }
    }

    public void ShowMainWindow()
    {
        if (MainWindow is not MainWindow main) return;
        if (!main.IsVisible) main.Show();
        if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Normal;
        main.Activate();
        main.Topmost = true;
        main.Topmost = false;
        main.Focus();
    }

    public void ShowSettings()
    {
        var window = new SettingsWindow();
        if (MainWindow is { IsVisible: true } main) window.Owner = main;
        window.ShowDialog();
        if (MainWindow is MainWindow m) m.RefreshAll();
    }

    public void ShowSnippets()
    {
        var window = new SnippetsWindow(pickMode: false);
        if (MainWindow is { IsVisible: true } main) window.Owner = main;
        window.ShowDialog();
    }

    public void ShowInfo(string title, string body)
    {
        var window = new InfoWindow(title, body);
        if (MainWindow is { IsVisible: true } main) window.Owner = main;
        window.ShowDialog();
    }

    public void ShowBatch()
    {
        var window = new BatchWindow();
        if (MainWindow is { IsVisible: true } main) window.Owner = main;
        window.ShowDialog();
    }

    public void ShowBackup()
    {
        var window = new BackupWindow();
        if (MainWindow is { IsVisible: true } main) window.Owner = main;
        window.ShowDialog();
        if (MainWindow is MainWindow m) m.RefreshAll();
    }

    public void ShowUpdate()
    {
        var window = new UpdateWindow();
        if (MainWindow is { IsVisible: true } main) window.Owner = main;
        window.ShowDialog();
    }

    public void ShowCloud()
    {
        var window = new CloudWindow();
        if (MainWindow is { IsVisible: true } main) window.Owner = main;
        window.ShowDialog();
        if (MainWindow is MainWindow m) m.RefreshAll();
    }

    public void ShowAi(string? initialText = null, string? initialAction = null)
    {
        var window = new AiWindow(initialText, initialAction);
        if (MainWindow is { IsVisible: true } main) window.Owner = main;
        window.ShowDialog();
    }

    public void ShowOcr()
    {
        ShowOcr(null);
    }

    public void ShowOcr(BitmapSource? capturedImage)
    {
        if (_ocrWindow is null || !_ocrWindow.IsLoaded)
        {
            _ocrWindow = new OcrWindow();
            _ocrWindow.Closed += (_, _) => _ocrWindow = null;
        }
        if (capturedImage is not null) _ocrWindow.SetImageFromCapture(capturedImage);
        if (MainWindow is { IsVisible: true } main && _ocrWindow.Owner is null) _ocrWindow.Owner = main;
        if (!_ocrWindow.IsVisible) _ocrWindow.Show();
        if (_ocrWindow.WindowState == WindowState.Minimized) _ocrWindow.WindowState = WindowState.Normal;
        _ocrWindow.Activate();
        _ocrWindow.Focus();
    }

    public async void BeginOcrCapture()
    {
        try
        {
            BitmapSource? captured = await OcrCaptureService.CaptureRegionInteractiveAsync();
            if (captured is null) return;
            ShowOcr(captured);
        }
        catch (Exception ex)
        {
            AppState.SetStatus(Loc.Format("StatusErrorFormat", ex.Message));
        }
    }

    public void SendTextToWorkspace(string text)
    {
        if (MainWindow is not MainWindow main) return;
        main.SetWorkspaceText(text);
        ShowMainWindow();
    }

    private async Task CheckUpdatesInBackgroundAsync(string repository)
    {
        try
        {
            using var client = new UpdateClient(repository, AppInfo.Version);
            UpdateCheckResult result = await client.CheckAsync(AppInfo.Version);
            if (!result.UpdateAvailable) return;
            await Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_reallyExit) return;
                ShowTrayBalloon(Loc.Get("UpdateTrayTitle"),
                    Loc.Format("UpdateTrayAvailableFormat", result.LatestVersion.ToString()), openUpdate: true);
            }));
        }
        catch
        {
            // Startup checks are silent; the user can run a manual check for details.
        }
    }

    public void ShowTrayBalloon(string title, string text, bool openUpdate = false)
    {
        if (!AppState.Settings.ShowDesktopNotifications) return;
        _tray?.ShowBalloon(title, text, openUpdate);
    }

    public void ExitApp()
    {
        if (_reallyExit) return;
        _reallyExit = true;
        AppState.SettingsChanged -= OnSettingsChanged;
        AppState.EnabledChanged -= OnEnabledChanged;
        if (_pollTimer is not null)
        {
            _pollTimer.Stop();
            _pollTimer = null;
        }
        try { SoundService.Stop(); } catch { }
        try { SpeechService.Stop(); } catch { }
        try { _clap?.Stop(); _clap?.Dispose(); } catch { }
        _clap = null;
        try { _hotkeys?.Dispose(); } catch { }
        _hotkeys = null;
        try { _tray?.Dispose(); } catch { }
        _tray = null;
        try { _showWindowWait?.Unregister(null); } catch { }
        _showWindowWait = null;
        try { _showWindowEvent?.Dispose(); } catch { }
        _showWindowEvent = null;
        try { _indicators?.Close(); } catch { }
        _indicators = null;
        try { _marker?.Close(); } catch { }
        _marker = null;
        try { _mutex?.ReleaseMutex(); } catch { }
        _mutex = null;
        Shutdown(0);
    }

    public bool ReallyExit => _reallyExit;

    private void ShowSplash(int milliseconds)
    {
        try
        {
            var splash = new SplashWindow();
            splash.Show();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                splash.Close();
            };
            timer.Start();
        }
        catch { }
    }

    // ------------------------------------------------------------------
    // In-process integration self-test (real clipboard capture / paste loop)
    // ------------------------------------------------------------------

    private async Task RunSelfTestAsync(string reportPath)
    {
        var lines = new List<string>();
        var stopwatch = Stopwatch.StartNew();
        Window? window = null;
        try
        {
            AppState.SaveSettings();
            lines.Add("data_dir=" + AppPaths.DataDirectory);
            lines.Add("settings_written=" + File.Exists(AppPaths.SettingsFile));
            lines.Add("portable=" + AppState.IsPortable);
            var box = new System.Windows.Controls.TextBox
            {
                AcceptsReturn = true,
                FontSize = 18,
                Background = new SolidColorBrush(Color.FromRgb(11, 17, 27)),
                Foreground = Brushes.White,
                CaretBrush = Brushes.White,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(12),
                VerticalContentAlignment = VerticalAlignment.Top
            };
            window = new Window
            {
                Title = "TypeFixer Self Test",
                Width = 520,
                Height = 180,
                Left = 80,
                Top = 80,
                WindowStartupLocation = WindowStartupLocation.Manual,
                ShowInTaskbar = false,
                Topmost = true,
                Content = new Border { Background = new SolidColorBrush(Color.FromRgb(17, 24, 39)), Child = box }
            };
            window.Show();
            window.Activate();
            window.Topmost = true;
            await Task.Delay(250);

            IntPtr hwnd = new WindowInteropHelper(window).Handle;

            // Single-file first-run extraction and the launching shell can keep stealing focus for
            // the first moments. Require the test window to hold the foreground continuously, not
            // just for a single sample, before any clipboard test starts.
            async Task<bool> EnsureForegroundAsync()
            {
                const int StableChecks = 6;
                const int StableStepMs = 60;
                for (int attempt = 0; attempt < 16; attempt++)
                {
                    if (!IsForegroundOwned())
                    {
                        Native.keybd_event(Native.VkMenu, 0, 0, UIntPtr.Zero);
                        Native.keybd_event(Native.VkMenu, 0, Native.KeyEventKeyUp, UIntPtr.Zero);
                        IntPtr fg = Native.GetForegroundWindow();
                        uint fgThread = fg != IntPtr.Zero ? Native.GetWindowThreadProcessId(fg, out _) : 0;
                        uint myThread = Native.GetCurrentThreadId();
                        bool attached = fgThread != 0 && Native.AttachThreadInput(myThread, fgThread, true);
                        try
                        {
                            Native.BringWindowToTop(hwnd);
                            Native.SwitchToThisWindow(hwnd, true);
                            Native.SetForegroundWindow(hwnd);
                            window.Activate();
                        }
                        finally
                        {
                            if (attached) Native.AttachThreadInput(myThread, fgThread, false);
                        }
                        await Task.Delay(120);
                        continue;
                    }
                    int stable = 0;
                    for (int i = 0; i < StableChecks && IsForegroundOwned(); i++)
                    {
                        stable++;
                        await Task.Delay(StableStepMs);
                    }
                    if (stable == StableChecks && IsForegroundOwned()) return true;
                }
                return IsForegroundOwned();
            }

            bool foreground = await EnsureForegroundAsync();
            lines.Add("foreground_acquired=" + foreground);
            if (!foreground)
            {
                lines.Add("SELFTEST SKIPPED (foreground window could not be acquired safely)");
                File.WriteAllLines(reportPath, lines);
                window.Close();
                Shutdown(0);
                return;
            }
            // Single-file first-run extraction can delay keyboard focus; let the test box settle.
            box.Focus();
            Keyboard.Focus(box);
            await Task.Delay(450);

            async Task<bool> Step(string name, string input, Func<string, string> transform, string expected)
            {
                bool pass = false;
                bool ok = false;
                string actual = "";
                string message = "";
                for (int attempt = 0; attempt < 3 && !pass; attempt++)
                {
                    await EnsureForegroundAsync();
                    box.Text = input;
                    box.Focus();
                    Keyboard.Focus(box);
                    box.SelectAll();
                    await Task.Delay(attempt == 0 ? 160 : 350);
                    var result = await ClipboardService.RunTransformAsync(transform);
                    await Task.Delay(200);
                    actual = box.Text;
                    ok = result.Ok;
                    message = result.Message;
                    pass = result.Ok && actual == expected;
                    if (!pass && attempt < 2) lines.Add($"{name}: retry_after_attempt_{attempt + 1} ok={result.Ok} resultLen={result.Text.Length} msg={message}");
                }
                lines.Add($"{name}: ok={ok} resultLen={actual.Length} expectedLen={expected.Length} actualLen={actual.Length} pass={pass} msg={message}");
                lines.Add($"  expected={expected}");
                lines.Add($"  actual={actual}");
                return pass;
            }

            bool all = true;
            all &= await Step("convert_fa", "sghl nkdh", t => AppState.Converter.ConvertVirtual(t, activeWindowLangEnglish: true), "سلام دنیا");
            all &= await Step("convert_back", "سلام دنیا", t => AppState.Converter.ConvertVirtual(t, activeWindowLangEnglish: false), "sghl nkdh");
            all &= await Step("reverse", "Hello World", t => LayoutConverter.ConvertReverse(t, true), "World Hello");
            all &= await Step("upper_lower", "Hello", LayoutConverter.ConvertUpperLower, "hello");

            // Real global hotkey path: RegisterHotKey -> WM_HOTKEY -> OperationRunner -> clipboard/reverse.
            using (var hotkeys = new HotkeyManager())
            {
                hotkeys.Apply();
                bool registered = hotkeys.Failures.Count == 0;
                bool hotkeyPass = false;
                for (int attempt = 0; attempt < 3 && !hotkeyPass; attempt++)
                {
                    await EnsureForegroundAsync();
                    box.Text = "Hello World";
                    box.Focus();
                    Keyboard.Focus(box);
                    box.SelectAll();
                    await Task.Delay(attempt == 0 ? 220 : 350);
                    Native.INPUT[] f6Down = { Native.KeyInput(0x75, false) };
                    Native.INPUT[] f6Up = { Native.KeyInput(0x75, true) };
                    Native.SendInput(1, f6Down, Marshal.SizeOf<Native.INPUT>());
                    await Task.Delay(55);
                    Native.SendInput(1, f6Up, Marshal.SizeOf<Native.INPUT>());
                    int waited = 0;
                    while (waited < 1800 && box.Text == "Hello World")
                    {
                        await Task.Delay(80);
                        waited += 80;
                    }
                    hotkeyPass = registered && box.Text == "World Hello";
                    if (!hotkeyPass) await Task.Delay(200);
                }
                lines.Add($"hotkey_f6: registered={registered} failures={hotkeys.Failures.Count} pass={hotkeyPass} actual={box.Text}");
                all &= hotkeyPass;
            }

            // Auto-selection: with no selection the current line is converted.
            bool noSelPass = false;
            bool noSelOk = false;
            string noSelMessage = "";
            for (int attempt = 0; attempt < 3 && !noSelPass; attempt++)
            {
                await EnsureForegroundAsync();
                box.Text = "sghl nkdh";
                box.Focus();
                Keyboard.Focus(box);
                box.Select(box.Text.Length, 0);
                await Task.Delay(attempt == 0 ? 140 : 300 + attempt * 150);
                var noSel = await ClipboardService.RunTransformAsync(t => AppState.Converter.ConvertVirtual(t, activeWindowLangEnglish: true));
                await Task.Delay(180);
                noSelOk = noSel.Ok;
                noSelMessage = noSel.Message;
                noSelPass = noSel.Ok && box.Text == "سلام دنیا";
            }
            lines.Add($"no_selection: ok={noSelOk} pass={noSelPass} expected=سلام دنیا actual={box.Text} msg={noSelMessage}");
            all &= noSelPass;

            // Partial selection: only the selected part may change.
            bool partialPass = false;
            bool partialOk = false;
            string partialMessage = "";
            for (int attempt = 0; attempt < 3 && !partialPass; attempt++)
            {
                await EnsureForegroundAsync();
                box.Text = "pre sghl post";
                box.Focus();
                Keyboard.Focus(box);
                box.Select(4, 4);
                await Task.Delay(attempt == 0 ? 140 : 300 + attempt * 150);
                var partial = await ClipboardService.RunTransformAsync(t => AppState.Converter.ConvertVirtual(t, activeWindowLangEnglish: true));
                await Task.Delay(180);
                partialOk = partial.Ok;
                partialMessage = partial.Message;
                partialPass = partial.Ok && box.Text == "pre سلام post";
            }
            lines.Add($"partial_selection: ok={partialOk} pass={partialPass} expected=pre سلام post actual={box.Text} msg={partialMessage}");
            all &= partialPass;

            // Clipboard content must be restored after an operation.
            bool clipPass = false;
            bool clipOk = false;
            string? restored = null;
            for (int attempt = 0; attempt < 3 && !clipPass; attempt++)
            {
                ClipboardService.SetClipboardText("KEEP-CLIP-123");
                await Task.Delay(80);
                await EnsureForegroundAsync();
                box.Text = "sghl";
                box.Focus();
                Keyboard.Focus(box);
                box.Select(0, 4);
                await Task.Delay(attempt == 0 ? 100 : 280 + attempt * 150);
                var clipOp = await ClipboardService.RunTransformAsync(t => AppState.Converter.ConvertVirtual(t, activeWindowLangEnglish: true));
                await Task.Delay(200);
                restored = ClipboardService.GetClipboardText();
                clipOk = clipOp.Ok;
                clipPass = clipOp.Ok && box.Text == "سلام" && restored == "KEEP-CLIP-123";
            }
            lines.Add($"clipboard_restore: ok={clipOk} pass={clipPass} actual={box.Text} clipboard={restored}");
            all &= clipPass;

            await EnsureForegroundAsync();
            box.Text = string.Empty;
            box.Focus();
            Keyboard.Focus(box);
            await Task.Delay(150);
            lines.Add("inject_pre: fgOwned=" + IsForegroundOwned() + " keyboardFocus=" + box.IsKeyboardFocused);
            var inject = await ClipboardService.InjectTextAsync("متن تست");
            await Task.Delay(300);
            bool injectPass = inject.Ok && box.Text == "متن تست";
            lines.Add($"inject_snippet: ok={inject.Ok} len={box.Text.Length} pass={injectPass} msg={inject.Message}");
            if (!injectPass)
            {
                // Retry once: clipboard timing can be delayed by first-run single-file extraction or user input.
                await EnsureForegroundAsync();
                box.Text = string.Empty;
                box.Focus();
                Keyboard.Focus(box);
                await Task.Delay(250);
                inject = await ClipboardService.InjectTextAsync("متن تست");
                await Task.Delay(350);
                injectPass = inject.Ok && box.Text == "متن تست";
                lines.Add($"inject_retry: ok={inject.Ok} len={box.Text.Length} pass={injectPass} msg={inject.Message}");
            }
            all &= injectPass;

            lines.Add("elapsed_ms=" + stopwatch.ElapsedMilliseconds);
            lines.Add(all ? "SELFTEST PASS" : "SELFTEST FAIL");
            File.WriteAllLines(reportPath, lines);
            window.Close();
            Shutdown(all ? 0 : 1);
        }
        catch (Exception ex)
        {
            lines.Add("EXCEPTION " + ex);
            lines.Add("SELFTEST FAIL");
            try { File.WriteAllLines(reportPath, lines); } catch { }
            try { window?.Close(); } catch { }
            Shutdown(1);
        }
    }

    private static bool IsForegroundOwned()
    {
        IntPtr fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        Native.GetWindowThreadProcessId(fg, out uint pid);
        return pid == (uint)Environment.ProcessId;
    }

    // ------------------------------------------------------------------
    // OCR engine test mode (used by automated verification)
    // ------------------------------------------------------------------

    private async Task RunOcrTestAsync()
    {
        string output = _ocrTestOut ?? Path.Combine(Path.GetTempPath(), "typefixer-ocr.txt");
        try
        {
            System.Windows.Media.Imaging.BitmapSource image = OcrService.LoadImageFile(_ocrTestPath!);
            string langText = string.IsNullOrWhiteSpace(_ocrTestLang) ? AppState.Settings.OcrLanguage : _ocrTestLang!;
            List<string> languages = OcrLanguageDetector.ParseSelection(langText, AppState.Settings.OcrLanguage).ToList();
            if (string.Equals(_ocrTestEngine, "windows", StringComparison.OrdinalIgnoreCase))
            {
                byte[] colorPng = OcrImage.PrepareColorPng(image, WindowsOcrService.MaxImageDimension);
                WindowsOcrCandidate? windows = await WindowsOcrService.TryRecognizeAsync(colorPng, languages);
                if (windows is null)
                    throw new OcrException(OcrError.EngineFailed, "Windows OCR is not available for the requested language.");
                File.WriteAllText(output, windows.Text, new System.Text.UTF8Encoding(false));
                File.WriteAllText(output + ".meta.txt",
                    $"lang={windows.LanguageCode}\nengine=windows\nwindows_langs={string.Join(",", WindowsOcrService.AvailableLanguageCodes())}\nauto={_ocrTestAuto}\nconfidence={windows.Score.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)}\nelapsed_ms={windows.Elapsed.TotalMilliseconds.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)}\n",
                    new System.Text.UTF8Encoding(false));
                Shutdown(0);
                return;
            }
            OcrResult result = await OcrService.RecognizeAsync(image, languages, _ocrTestAuto, AppState.Settings.OcrLanguage,
                default, useWindowsOcr: !_ocrTestNoWindows && AppState.Settings.UseWindowsOcr);
            File.WriteAllText(output, result.Text, new System.Text.UTF8Encoding(false));
            string windowsLangs = string.Join(",", WindowsOcrService.AvailableLanguageCodes());
            File.WriteAllText(output + ".meta.txt",
                $"lang={result.LanguageCode}\nengine={result.Engine}\nwindows_langs={windowsLangs}\nauto={_ocrTestAuto}\nconfidence={result.Confidence.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)}\nelapsed_ms={result.Elapsed.TotalMilliseconds.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)}\n",
                new System.Text.UTF8Encoding(false));
            Shutdown(0);
        }
        catch (OcrException ex)
        {
            try { File.WriteAllText(output, "OCR ERROR " + ex.Code + ": " + ex.Message); } catch { }
            Shutdown(1);
        }
        catch (Exception ex)
        {
            try { File.WriteAllText(output, "OCR ERROR: " + ex.Message); } catch { }
            Shutdown(1);
        }
    }

    // ------------------------------------------------------------------
    // Offscreen rendering mode used for automated visual verification
    // ------------------------------------------------------------------

    private void RunRenderMode()
    {
        try
        {
            bool overlay = _renderView is "indicators" or "marker" or "splash";
            Window window = _renderView switch
            {
                "settings" => new SettingsWindow(),
                "snippets" => new SnippetsWindow(pickMode: false),
                "qr" => new QrWindow("سلام دنیا — TypeFixer " + AppInfo.Version),
                "welcome" => new WelcomeWindow(),
                "info" => new InfoWindow(Loc.Get("InfoAboutTitle"), UiText.AboutText()),
                "help" => new InfoWindow(Loc.Get("InfoHelpTitle"), Loc.Get("HelpText")),
                "snippetedit" => new SnippetEditWindow(Loc.Get("EditSnippetTitle"), "نمونهٔ متن"),
                "hotkey" => new HotkeyDialog(UiText.OperationTitle(Operation.ConvertLayout), Loc.Get("HkConvertDesc"), AppState.Settings.Hotkey("convert")),
                "batch" => Demo(new BatchWindow(), w => w.LoadDemo()),
                "backup" => Demo(new BackupWindow(), w => w.LoadDemo()),
                "update" => Demo(new UpdateWindow(), w => w.LoadDemo()),
                "ocr" => Demo(new OcrWindow(), w => w.LoadDemo()),
                "cloud" => Demo(new CloudWindow(), w => w.LoadDemo()),
                "ai" => Demo(new AiWindow(), w => w.LoadDemo()),
                "indicators" => new IndicatorsWindow(),
                "marker" => new LanguageMarkerWindow(),
                "splash" => new SplashWindow(),
                "dialog" => new Controls.AppDialog(new Controls.DialogOptions
                {
                    Title = Loc.Get("CloudTitle"),
                    Message = Loc.Get("CloudSyncForgetConfirm"),
                    Kind = Controls.DialogKind.Warning,
                    PrimaryText = Loc.Get("CommonYes"),
                    SecondaryText = Loc.Get("CommonNo"),
                    Danger = true
                }),
                "dialoginput" => new Controls.AppDialog(BuildPassphraseDemoOptions()),
                _ => new MainWindow()
            };
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = 40;
            window.Top = 40;
            window.ShowInTaskbar = false;
            if (!overlay) window.Topmost = true;
            if (!overlay && window is not Controls.AppDialog)
            {
                if (_renderWidth > 200) window.Width = _renderWidth;
                if (_renderHeight > 200) window.Height = _renderHeight;
            }
            window.Show();
            if (window is LanguageMarkerWindow marker) marker.ShowAt("FA", true, 200, 200);
            else if (window is IndicatorsWindow indicators) indicators.RefreshState();
            window.Activate();
            if (!overlay) window.Topmost = true;
            IntPtr renderHandle = new WindowInteropHelper(window).Handle;
            if (renderHandle != IntPtr.Zero)
                SetWindowPos(renderHandle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0040);
            Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Thread.Sleep(_renderView == "qr" ? 650 : 350);
            if (_renderScroll is double scroll)
            {
                ScrollViewer? viewer = FindVisualChild<ScrollViewer>(window);
                if (viewer is not null)
                {
                    viewer.ScrollToVerticalOffset(viewer.ScrollableHeight * scroll);
                    Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                    Thread.Sleep(200);
                }
            }
            Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            CaptureWindow(window, _renderTarget!);
            window.Close();
        }
        catch (Exception ex)
        {
            try { File.WriteAllText((_renderTarget ?? "render") + ".error.txt", ex.ToString()); } catch { }
        }
        finally
        {
            Shutdown(0);
        }
    }

    private static T Demo<T>(T window, Action<T> load) where T : Window
    {
        load(window);
        return window;
    }

    private static Controls.DialogOptions BuildPassphraseDemoOptions()
    {
        var options = new Controls.DialogOptions
        {
            Title = Loc.Get("CloudSetupPassTitle"),
            Message = Loc.Get("CloudSetupPassMessage"),
            Kind = Controls.DialogKind.Question,
            PrimaryText = Loc.Get("CommonContinue"),
            SecondaryText = Loc.Get("CommonCancel")
        };
        options.Fields.Add(new Controls.DialogField
        {
            Label = Loc.Get("CloudSyncPassphrase"),
            IsPassword = true,
            Hint = Loc.Get("CloudPassphraseHint"),
            MinLength = 8
        });
        options.Fields.Add(new Controls.DialogField
        {
            Label = Loc.Get("CloudSyncPassphraseConfirm"),
            IsPassword = true,
            MustMatchPrevious = true
        });
        return options;
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            T? nested = FindVisualChild<T>(child);
            if (nested is not null) return nested;
        }
        return null;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    private static void CaptureWindow(Window window, string path)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero || !Native.GetWindowRect(hwnd, out Native.RECT rect)) return;
        int width = Math.Max(1, rect.Right - rect.Left);
        int height = Math.Max(1, rect.Bottom - rect.Top);
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        if (Environment.GetEnvironmentVariable("TYPEFIXER_RENDER_VISUAL") == "1" &&
            window.Content is FrameworkElement content && content.ActualWidth >= 1 && content.ActualHeight >= 1)
        {
            int cw = Math.Max(1, (int)Math.Ceiling(content.ActualWidth));
            int ch = Math.Max(1, (int)Math.Ceiling(content.ActualHeight));
            var rtb = new RenderTargetBitmap(cw, ch, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(content);
            // The window paints its own Background in the chrome template, which is not part of the
            // root content; draw it behind the content for both directions (LTR used to stay transparent).
            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                dc.DrawRectangle(window.Background ?? Brushes.Black, null, new Rect(0, 0, cw, ch));
                if (window.FlowDirection == FlowDirection.RightToLeft)
                {
                    dc.PushTransform(new ScaleTransform(-1, 1, cw / 2.0, ch / 2.0));
                    dc.DrawImage(rtb, new Rect(0, 0, cw, ch));
                    dc.Pop();
                }
                else
                {
                    dc.DrawImage(rtb, new Rect(0, 0, cw, ch));
                }
            }
            var output = new RenderTargetBitmap(cw, ch, 96, 96, PixelFormats.Pbgra32);
            output.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(output));
            using FileStream stream = File.Create(path);
            encoder.Save(stream);
            return;
        }

        using var bitmap = new System.Drawing.Bitmap(width, height);
        using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(rect.Left, rect.Top, 0, 0, new System.Drawing.Size(width, height));
        }
        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }
}
