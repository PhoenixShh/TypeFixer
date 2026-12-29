using System.Windows;
using TypeFlow.App.Controls;
using TypeFlow.App.Localization;
using TypeFlow.Core;

namespace TypeFlow.App.Services;

/// <summary>Executes each TypeFixer operation (hotkey, tray, main window button or trigger).</summary>
public static class OperationRunner
{
    public static async void RunFromHotkey(Operation operation)
    {
        await ExecuteAsync(operation);
    }

    public static async Task ExecuteAsync(Operation operation)
    {
        if (operation == Operation.None) return;
        if (!AppState.IsEnabled)
        {
            AppState.SetStatus(Loc.Get("StatusDisabled"), StatusKind.Warning);
            return;
        }
        if (AppState.IsOperationRunning) return;
        AppState.IsOperationRunning = true;
        try
        {
            SoundService.PlayIfEnabled();
            switch (operation)
            {
                case Operation.ConvertLayout: await ConvertLayoutAsync(); break;
                case Operation.Reverse: await ReverseAsync(); break;
                case Operation.UpperLower: await UpperLowerAsync(); break;
                case Operation.WebSearch: await WebSearchAsync(); break;
                case Operation.WebTranslate: await WebTranslateAsync(); break;
                case Operation.QrCode: await QrCodeAsync(); break;
                case Operation.SaveSnippet: await SaveSnippetAsync(); break;
                case Operation.LoadSnippet: await LoadSnippetAsync(); break;
                case Operation.Talk: await TalkAsync(); break;
            }
        }
        catch (Exception ex)
        {
            AppState.SetStatus(Loc.Format("StatusErrorFormat", ex.Message), StatusKind.Error);
        }
        finally
        {
            AppState.IsOperationRunning = false;
        }
    }

    private static async Task ConvertLayoutAsync()
    {
        IntPtr foreground = Native.GetForegroundWindow();
        int activeLcid = Native.ActiveLayoutLcid(foreground);
        bool activeEnglish = activeLcid == 0 || LanguageCatalog.IsEnglishLcid(activeLcid);
        if (!activeEnglish && !LanguageCatalog.IsSupportedSecondary(activeLcid))
        {
            AppState.SetStatus(Loc.Get("StatusActiveLangUnsupported"), StatusKind.Warning);
            return;
        }

        LayoutConverter converter = activeEnglish
            ? AppState.Converter
            : AppState.GetConverter(activeLcid, AppState.Settings.IgnoreUpperCase, AppState.Settings.UseWindowsVirtualChars);

        var result = await ClipboardService.RunTransformAsync(text => converter.ConvertVirtual(text, activeEnglish));
        if (result.Ok && !string.IsNullOrEmpty(result.Text))
        {
            AppState.SetStatus(Loc.Format("StatusConvertedFormat", result.Text), StatusKind.Success);
            await LanguageService.SwitchToAsync(activeEnglish ? converter.SecondaryLcid : LayoutConverter.PrimaryLcid, foreground);
        }
        else
        {
            AppState.SetStatus(string.IsNullOrEmpty(result.Message) ? Loc.Get("StatusNoSelection") : result.Message, StatusKind.Warning);
        }
    }

    private static async Task ReverseAsync()
    {
        if (AppState.Settings.ReverseSpecialMode)
            await LanguageService.SwitchToAsync(LayoutConverter.PrimaryLcid, Native.GetForegroundWindow());
        bool ignoreEnglish = AppState.Settings.IgnoreEnglishWhenReverse;
        var result = await ClipboardService.RunTransformAsync(text => LayoutConverter.ConvertReverse(text, ignoreEnglish));
        if (result.Ok && !string.IsNullOrEmpty(result.Text))
            AppState.SetStatus(Loc.Format("StatusReversedFormat", result.Text), StatusKind.Success);
        else
            AppState.SetStatus(string.IsNullOrEmpty(result.Message) ? Loc.Get("StatusNoSelection") : result.Message, StatusKind.Warning);
    }

    private static async Task UpperLowerAsync()
    {
        var result = await ClipboardService.RunTransformAsync(LayoutConverter.ConvertUpperLower);
        if (result.Ok && !string.IsNullOrEmpty(result.Text))
            AppState.SetStatus(Loc.Format("StatusCaseFormat", result.Text), StatusKind.Success);
        else
            AppState.SetStatus(string.IsNullOrEmpty(result.Message) ? Loc.Get("StatusNoSelection") : result.Message, StatusKind.Warning);
    }

    private static async Task WebSearchAsync()
    {
        var capture = await ClipboardService.ReadSelectionAsync();
        if (!capture.Ok) { AppState.SetStatus(capture.Message, StatusKind.Error); return; }
        if (string.IsNullOrWhiteSpace(capture.Text)) { AppState.SetStatus(Loc.Get("StatusNoSelection"), StatusKind.Warning); return; }
        OpenSafeUrl(WebLinks.SearchUrl(capture.Text.Trim()));
        AppState.SetStatus(Loc.Get("StatusWebSearchOpened"), StatusKind.Info);
    }

    private static async Task WebTranslateAsync()
    {
        var capture = await ClipboardService.ReadSelectionAsync();
        if (!capture.Ok) { AppState.SetStatus(capture.Message, StatusKind.Error); return; }
        if (string.IsNullOrWhiteSpace(capture.Text)) { AppState.SetStatus(Loc.Get("StatusNoSelection"), StatusKind.Warning); return; }
        OpenSafeUrl(WebLinks.TranslateUrl(capture.Text.Trim(), AppState.Settings.TranslateToLang, AppState.Settings.TranslateBiDirectional));
        AppState.SetStatus(Loc.Get("StatusWebTranslateOpened"), StatusKind.Info);
    }

    private static async Task QrCodeAsync()
    {
        var capture = await ClipboardService.ReadSelectionAsync();
        if (!capture.Ok) { AppState.SetStatus(capture.Message, StatusKind.Error); return; }
        if (string.IsNullOrEmpty(capture.Text)) { AppState.SetStatus(Loc.Get("StatusNoSelection"), StatusKind.Warning); return; }
        var window = new QrWindow(capture.Text);
        window.Show();
        AppState.SetStatus(Loc.Get("StatusQrReady"), StatusKind.Info);
    }

    private static async Task SaveSnippetAsync()
    {
        var capture = await ClipboardService.ReadSelectionAsync();
        if (!capture.Ok) { AppState.SetStatus(capture.Message, StatusKind.Error); return; }
        if (string.IsNullOrWhiteSpace(capture.Text)) { AppState.SetStatus(Loc.Get("StatusNoSelection"), StatusKind.Warning); return; }
        if (!Dialogs.Confirm(null, Loc.Get("AppName"), Loc.Get("ConfirmAddSnippet"), DialogKind.Question)) { AppState.SetStatus(Loc.Get("StatusSnippetCancelled"), StatusKind.Info); return; }
        if (AppState.Snippets.Add(capture.Text))
        {
            AppState.RaiseSnippetsChanged();
            AppState.SetStatus(Loc.Get("StatusSnippetSaved"), StatusKind.Success);
        }
        else
        {
            AppState.SetStatus(Loc.Get("StatusSnippetFull"), StatusKind.Warning);
        }
    }

    private static async Task LoadSnippetAsync()
    {
        // Remember which application invoked the picker: closing the dialog does not reliably
        // return foreground to it, and pasting into whatever happens to be active would be wrong.
        // When invoked from our own tray/main window there is no external target yet; the
        // fallback below waits for the user's previous application after the picker closes.
        IntPtr target = Native.GetForegroundWindow();
        if (target != IntPtr.Zero && IsOwnProcessWindow(target)) target = IntPtr.Zero;
        var window = new SnippetsWindow(pickMode: true);
        bool? result = window.ShowDialog();
        if (result != true || string.IsNullOrEmpty(window.SelectedText)) return;

        if (target != IntPtr.Zero)
        {
            if (!await RestoreForegroundAsync(target, 1200))
            {
                AppState.SetStatus(Loc.Get("StatusTargetNotFound"), StatusKind.Error);
                return;
            }
        }
        else if (!await WaitForForegroundOutsideOwnProcessAsync(900))
        {
            AppState.SetStatus(Loc.Get("StatusTargetNotFound"), StatusKind.Error);
            return;
        }
        var inject = await ClipboardService.InjectTextAsync(window.SelectedText, target);
        AppState.SetStatus(inject.Ok ? Loc.Get("StatusSnippetInserted") : inject.Message, inject.Ok ? StatusKind.Success : StatusKind.Error);
    }

    private static async Task<bool> WaitForForegroundOutsideOwnProcessAsync(int timeoutMs)
    {
        int waited = 0;
        while (waited < timeoutMs)
        {
            IntPtr foreground = Native.GetForegroundWindow();
            if (foreground != IntPtr.Zero && !IsOwnProcessWindow(foreground)) return true;
            await Task.Delay(50);
            waited += 50;
        }
        return false;
    }

    private static bool IsOwnProcessWindow(IntPtr window)
    {
        if (window == IntPtr.Zero) return false;
        Native.GetWindowThreadProcessId(window, out uint pid);
        return pid == (uint)Environment.ProcessId;
    }

    private static async Task<bool> RestoreForegroundAsync(IntPtr target, int timeoutMs)
    {
        if (!Native.IsWindow(target)) return false;
        int waited = 0;
        while (waited < timeoutMs)
        {
            IntPtr current = Native.GetForegroundWindow();
            if (current == target)
            {
                // Activation is asynchronous inside the target app; give it a moment to restore
                // keyboard focus to its edit control before any paste is sent.
                await Task.Delay(180);
                waited += 180;
                if (Native.GetForegroundWindow() == target) return true;
                continue;
            }
            // We just closed our own dialog, so the process normally still owns the foreground
            // lock. Activate without the Alt tap first: an Alt tap immediately before activation
            // can make WPF targets activate without restoring keyboard focus to their edit control.
            if (waited >= 320)
            {
                Native.keybd_event(Native.VkMenu, 0, 0, UIntPtr.Zero);
                Native.keybd_event(Native.VkMenu, 0, Native.KeyEventKeyUp, UIntPtr.Zero);
                await Task.Delay(50);
                current = Native.GetForegroundWindow();
                if (current == target) continue;
            }
            uint fgThread = current != IntPtr.Zero ? Native.GetWindowThreadProcessId(current, out _) : 0;
            uint myThread = Native.GetCurrentThreadId();
            bool attached = fgThread != 0 && Native.AttachThreadInput(myThread, fgThread, true);
            try
            {
                Native.BringWindowToTop(target);
                Native.SetForegroundWindow(target);
            }
            finally
            {
                if (attached) Native.AttachThreadInput(myThread, fgThread, false);
            }
            await Task.Delay(80);
            waited += 80;
        }
        IntPtr last = Native.GetForegroundWindow();
        if (last != target) return false;
        await Task.Delay(180);
        return Native.GetForegroundWindow() == target;
    }

    private static async Task TalkAsync()
    {
        var capture = await ClipboardService.ReadSelectionAsync();
        if (!capture.Ok) { AppState.SetStatus(capture.Message, StatusKind.Error); return; }
        if (string.IsNullOrWhiteSpace(capture.Text)) { AppState.SetStatus(Loc.Get("StatusNoSelection"), StatusKind.Warning); return; }
        var result = SpeechService.Speak(capture.Text, rate: -1);
        AppState.SetStatus(result.Message, StatusKind.Info);
    }

    public static void OpenSafeUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return;
        Native.ShellExecute(IntPtr.Zero, "open", uri.AbsoluteUri, null, null, 1);
    }

    public static void OpenFolder(string folder)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(folder)) return;
            string full = Path.GetFullPath(folder);
            if (!Directory.Exists(full)) return;
            Native.ShellExecute(IntPtr.Zero, "open", full, null, null, 1);
        }
        catch { }
    }

    public static void OpenLocalFile(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            string full = Path.GetFullPath(path);
            if (!File.Exists(full)) return;
            Native.ShellExecute(IntPtr.Zero, "open", full, null, Path.GetDirectoryName(full), 1);
        }
        catch { }
    }
}
