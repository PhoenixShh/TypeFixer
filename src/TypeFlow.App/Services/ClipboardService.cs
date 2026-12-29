using System.Runtime.InteropServices;
using System.Windows;
using TypeFlow.App.Localization;
using TypeFlow.Core;
using Clipboard = System.Windows.Clipboard;
using DataFormats = System.Windows.DataFormats;
using DataObject = System.Windows.DataObject;

namespace TypeFlow.App.Services;

/// <summary>
/// TypeFixer-compatible text capture and injection: save clipboard, Ctrl+C, fall back to selecting the
/// current line (Home / Shift+End, Word direction adjustment, Ctrl+A for Adobe, Excel edit mode)
/// when nothing was selected, transform, Ctrl+V, then restore the clipboard.
/// </summary>
public static class ClipboardService
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private enum TargetKind { Other, Word, Excel, Adobe }

    private sealed class ClipboardSnapshot
    {
        public bool Captured { get; init; }
        public DataObject? Data { get; init; }
    }

    public static bool IsBusy => Gate.CurrentCount == 0;

    public static string? GetClipboardText()
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try { return Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty; }
            catch (COMException) { Thread.Sleep(20); }
            catch (Exception) { return null; }
        }
        return null;
    }

    public static bool SetClipboardText(string text)
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                var data = new DataObject();
                data.SetData(DataFormats.UnicodeText, text);
                Clipboard.SetDataObject(data, true);
                return true;
            }
            catch (COMException) { Thread.Sleep(20); }
            catch (Exception) { return false; }
        }
        return false;
    }

    private static ClipboardSnapshot CaptureClipboard()
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                IDataObject? current = Clipboard.GetDataObject();
                if (current is null) return new ClipboardSnapshot { Captured = true, Data = null };
                var copy = new DataObject();
                foreach (string format in current.GetFormats(autoConvert: false))
                {
                    try
                    {
                        object? value = current.GetData(format, autoConvert: false);
                        if (value is null) continue;
                        if (value is MemoryStream stream) value = new MemoryStream(stream.ToArray());
                        copy.SetData(format, value, false);
                    }
                    catch
                    {
                        // Skip a format that cannot be cloned; remaining formats and text fallback still apply.
                    }
                }
                return new ClipboardSnapshot { Captured = true, Data = copy };
            }
            catch (COMException) { Thread.Sleep(20); }
            catch (Exception) { return new ClipboardSnapshot { Captured = false }; }
        }
        return new ClipboardSnapshot { Captured = false };
    }

    private static async Task RestoreClipboardAsync(ClipboardSnapshot snapshot, string? beforeText)
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                if (snapshot.Captured)
                {
                    if (snapshot.Data is not null && snapshot.Data.GetFormats(autoConvert: false).Length > 0)
                    {
                        Clipboard.SetDataObject(snapshot.Data, true);
                        return;
                    }
                    Clipboard.Clear();
                    return;
                }
                if (!string.IsNullOrEmpty(beforeText))
                {
                    Clipboard.SetText(beforeText);
                    return;
                }
                Clipboard.Clear();
                return;
            }
            catch (COMException) { await Task.Delay(20); }
            catch (Exception) { break; }
        }
        if (!string.IsNullOrEmpty(beforeText)) SetClipboardText(beforeText);
    }

    private static bool SendInputChecked(Native.INPUT[] inputs) =>
        Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Native.INPUT>()) == inputs.Length;

    private static async Task<bool> SendCtrlAsync(byte virtualKey, IntPtr targetWindow, int holdMs = 55)
    {
        if (targetWindow != IntPtr.Zero && Native.GetForegroundWindow() != targetWindow) return false;
        Native.INPUT[] down =
        {
            Native.KeyInput(Native.VkControl, false),
            Native.KeyInput(virtualKey, false)
        };
        Native.INPUT[] up =
        {
            Native.KeyInput(virtualKey, true),
            Native.KeyInput(Native.VkControl, true)
        };
        if (!SendInputChecked(down)) return false;
        await Task.Delay(holdMs);
        if (SendInputChecked(up)) return true;
        Native.keybd_event(virtualKey, 0, Native.KeyEventKeyUp, UIntPtr.Zero);
        Native.keybd_event(Native.VkControl, 0, Native.KeyEventKeyUp, UIntPtr.Zero);
        return false;
    }

    private static async Task<bool> SendKeyAsync(byte virtualKey, IntPtr targetWindow, bool shift = false, int holdMs = 18)
    {
        if (targetWindow != IntPtr.Zero && Native.GetForegroundWindow() != targetWindow) return false;
        var down = new List<Native.INPUT>(2);
        if (shift) down.Add(Native.KeyInput(Native.VkShift, false));
        down.Add(Native.KeyInput(virtualKey, false));
        var up = new List<Native.INPUT>(2);
        up.Add(Native.KeyInput(virtualKey, true));
        if (shift) up.Add(Native.KeyInput(Native.VkShift, true));

        Native.INPUT[] downArray = down.ToArray();
        Native.INPUT[] upArray = up.ToArray();
        if (!SendInputChecked(downArray)) return false;
        await Task.Delay(holdMs);
        if (SendInputChecked(upArray)) return true;
        Native.keybd_event(virtualKey, 0, Native.KeyFlags(virtualKey, true), UIntPtr.Zero);
        if (shift) Native.keybd_event(Native.VkShift, 0, Native.KeyEventKeyUp, UIntPtr.Zero);
        return false;
    }

    private static string WindowTitle(IntPtr targetWindow) => Native.GetWindowTitle(targetWindow);

    private static TargetKind KindOf(IntPtr targetWindow)
    {
        string title = WindowTitle(targetWindow);
        if (title.Contains("Microsoft Word", StringComparison.OrdinalIgnoreCase)) return TargetKind.Word;
        if (IsExcelWindow(targetWindow, title)) return TargetKind.Excel;
        if (title.Contains("Adobe", StringComparison.OrdinalIgnoreCase)) return TargetKind.Adobe;
        return TargetKind.Other;
    }

    private static bool IsExcelWindow(IntPtr targetWindow, string? title = null)
    {
        title ??= WindowTitle(targetWindow);
        if (title.Contains("Microsoft Excel", StringComparison.OrdinalIgnoreCase)
            || title.EndsWith(" - Excel", StringComparison.OrdinalIgnoreCase)) return true;
        var className = new System.Text.StringBuilder(64);
        Native.GetClassName(targetWindow, className, className.Capacity);
        return className.ToString().Contains("XLMAIN", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<bool> SelectLineFallbackAsync(IntPtr targetWindow, TargetKind kind)
    {
        if (kind == TargetKind.Adobe)
            return await SendCtrlAsync(Native.VkA, targetWindow, 45);
        if (kind == TargetKind.Word)
        {
            if (!await SendKeyAsync(Native.VkHome, targetWindow)) return false;
            await Task.Delay(15);
            if (!await SendKeyAsync(Native.VkEnd, targetWindow, shift: true)) return false;
            await Task.Delay(15);
            int lcid = Native.ActiveLayoutLcid(targetWindow);
            bool english = lcid == 0 || LanguageCatalog.IsEnglishLcid(lcid);
            return await SendKeyAsync(english ? Native.VkLeft : Native.VkRight, targetWindow, shift: true);
        }
        if (!await SendKeyAsync(Native.VkHome, targetWindow)) return false;
        await Task.Delay(15);
        return await SendKeyAsync(Native.VkEnd, targetWindow, shift: true);
    }

    private static bool AnyModifierDown() =>
        (Native.GetAsyncKeyState(Native.VkShift) & 0x8000) != 0 ||
        (Native.GetAsyncKeyState(Native.VkControl) & 0x8000) != 0 ||
        (Native.GetAsyncKeyState(Native.VkMenu) & 0x8000) != 0 ||
        (Native.GetAsyncKeyState(Native.VkLWin) & 0x8000) != 0 ||
        (Native.GetAsyncKeyState(Native.VkRWin) & 0x8000) != 0;

    private static async Task<bool> WaitForModifiersReleasedAsync(int timeoutMs = 1200)
    {
        int waited = 0;
        while (AnyModifierDown())
        {
            if (waited >= timeoutMs) return false;
            await Task.Delay(12);
            waited += 12;
        }
        await Task.Delay(25);
        return true;
    }

    private static async Task<bool> WaitForClipboardChangeAsync(uint sequenceBefore, int timeoutMs = 360)
    {
        int waited = 0;
        while (waited < timeoutMs)
        {
            if (Native.GetClipboardSequenceNumber() != sequenceBefore) return true;
            await Task.Delay(12);
            waited += 12;
        }
        return false;
    }

    private sealed class CaptureResult
    {
        public bool Ok { get; init; }
        public string Message { get; init; } = string.Empty;
        public string Text { get; init; } = string.Empty;
        public IntPtr TargetWindow { get; init; }
        public TargetKind Kind { get; init; }
        public ClipboardSnapshot Snapshot { get; init; } = new();
        public string? BeforeText { get; init; }
    }

    private static async Task<CaptureResult> CaptureSelectionCoreAsync(bool selectLineFallback)
    {
        if (!await WaitForModifiersReleasedAsync())
            return new CaptureResult { Ok = false, Message = Loc.Get("ClipModifiersNotReleased") };

        IntPtr targetWindow = Native.GetForegroundWindow();
        if (targetWindow == IntPtr.Zero)
            return new CaptureResult { Ok = false, Message = Loc.Get("ClipNoForeground") };

        TargetKind kind = KindOf(targetWindow);
        string? beforeText = GetClipboardText();
        ClipboardSnapshot snapshot = CaptureClipboard();
        if (kind == TargetKind.Excel)
        {
            // Original beforeConvert switches Excel into cell edit mode before copying.
            if (!await SendCtrlAsync(Native.VkReturn, targetWindow, 45))
            {
                await RestoreClipboardAsync(snapshot, beforeText);
                string failMessage = Native.GetForegroundWindow() != targetWindow ? Loc.Get("ClipTargetChanged") : Loc.Get("ClipInputBlocked");
                return new CaptureResult { Ok = false, Message = failMessage };
            }
            await Task.Delay(25);
        }
        try { Clipboard.Clear(); } catch { }

        uint sequenceBefore = Native.GetClipboardSequenceNumber();
        if (!await SendCtrlAsync(Native.VkC, targetWindow, 65))
        {
            await RestoreClipboardAsync(snapshot, beforeText);
            string failMessage = Native.GetForegroundWindow() != targetWindow ? Loc.Get("ClipTargetChanged") : Loc.Get("ClipInputBlocked");
            return new CaptureResult { Ok = false, Message = failMessage };
        }
        bool copied = await WaitForClipboardChangeAsync(sequenceBefore, 360);
        string? selected = copied ? GetClipboardText() : string.Empty;

        if (Native.GetForegroundWindow() != targetWindow)
        {
            await RestoreClipboardAsync(snapshot, beforeText);
            return new CaptureResult { Ok = false, Message = Loc.Get("ClipTargetChanged") };
        }

        if (string.IsNullOrEmpty(selected) && selectLineFallback)
        {
            for (int attempt = 0; attempt < 2 && string.IsNullOrEmpty(selected); attempt++)
            {
                if (!await SelectLineFallbackAsync(targetWindow, kind))
                {
                    await RestoreClipboardAsync(snapshot, beforeText);
                    string failMessage = Native.GetForegroundWindow() != targetWindow ? Loc.Get("ClipTargetChanged") : Loc.Get("ClipInputBlocked");
                    return new CaptureResult { Ok = false, Message = failMessage };
                }
                await Task.Delay(55);
                uint seq2 = Native.GetClipboardSequenceNumber();
                if (!await SendCtrlAsync(Native.VkC, targetWindow, 65))
                {
                    await RestoreClipboardAsync(snapshot, beforeText);
                    string failMessage = Native.GetForegroundWindow() != targetWindow ? Loc.Get("ClipTargetChanged") : Loc.Get("ClipInputBlocked");
                    return new CaptureResult { Ok = false, Message = failMessage };
                }
                bool copied2 = await WaitForClipboardChangeAsync(seq2, 320);
                selected = copied2 ? GetClipboardText() : string.Empty;
                if (Native.GetForegroundWindow() != targetWindow)
                {
                    await RestoreClipboardAsync(snapshot, beforeText);
                    return new CaptureResult { Ok = false, Message = Loc.Get("ClipTargetChanged") };
                }
                if (string.IsNullOrEmpty(selected)) await Task.Delay(40);
            }
        }

        return new CaptureResult
        {
            Ok = true,
            Message = string.Empty,
            Text = selected ?? string.Empty,
            TargetWindow = targetWindow,
            Kind = kind,
            Snapshot = snapshot,
            BeforeText = beforeText
        };
    }

    /// <summary>Reads the selected text (with fallback selection) and restores the clipboard afterwards.</summary>
    public static async Task<(bool Ok, string Message, string Text)> ReadSelectionAsync()
    {
        await Gate.WaitAsync();
        try
        {
            CaptureResult capture = await CaptureSelectionCoreAsync(selectLineFallback: true);
            if (!capture.Ok) return (false, capture.Message, string.Empty);
            await RestoreClipboardAsync(capture.Snapshot, capture.BeforeText);
            return (true, string.Empty, capture.Text);
        }
        finally { Gate.Release(); }
    }

    /// <summary>Captures the selection, transforms it, pastes the result back and restores the clipboard.</summary>
    public static async Task<(bool Ok, string Message, string Text)> RunTransformAsync(Func<string, string> transform)
    {
        await Gate.WaitAsync();
        try
        {
            CaptureResult capture = await CaptureSelectionCoreAsync(selectLineFallback: true);
            if (!capture.Ok) return (false, capture.Message, string.Empty);
            if (string.IsNullOrEmpty(capture.Text))
            {
                await RestoreClipboardAsync(capture.Snapshot, capture.BeforeText);
                return (false, Loc.Get("ClipNoSelection"), string.Empty);
            }

            string transformed;
            try { transformed = transform(capture.Text); }
            catch (Exception ex)
            {
                await RestoreClipboardAsync(capture.Snapshot, capture.BeforeText);
                return (false, Loc.Format("ClipTransformErrorFormat", ex.Message), string.Empty);
            }

            if (string.IsNullOrEmpty(transformed))
            {
                await RestoreClipboardAsync(capture.Snapshot, capture.BeforeText);
                return (true, Loc.Get("ClipNoChange"), string.Empty);
            }

            if (!SetClipboardText(transformed))
            {
                await RestoreClipboardAsync(capture.Snapshot, capture.BeforeText);
                return (false, Loc.Get("ClipClipboardUnavailable"), string.Empty);
            }
            for (int i = 0; i < 6; i++)
            {
                if (GetClipboardText() == transformed) break;
                await Task.Delay(12);
            }
            await Task.Delay(25);

            if (Native.GetForegroundWindow() != capture.TargetWindow)
            {
                await RestoreClipboardAsync(capture.Snapshot, capture.BeforeText);
                return (false, Loc.Get("ClipTargetChanged"), string.Empty);
            }

            if (!await SendCtrlAsync(Native.VkV, capture.TargetWindow, 55))
            {
                await RestoreClipboardAsync(capture.Snapshot, capture.BeforeText);
                string failMessage = Native.GetForegroundWindow() != capture.TargetWindow ? Loc.Get("ClipTargetChanged") : Loc.Get("ClipInputBlocked");
                return (false, failMessage, string.Empty);
            }
            await Task.Delay(capture.Kind == TargetKind.Excel ? 180 : 220);
            if (capture.Kind == TargetKind.Excel)
            {
                bool committed = await SendCtrlAsync(Native.VkReturn, capture.TargetWindow, 45);
                await Task.Delay(50);
                if (!committed)
                {
                    await RestoreClipboardAsync(capture.Snapshot, capture.BeforeText);
                    string failMessage = Native.GetForegroundWindow() != capture.TargetWindow ? Loc.Get("ClipTargetChanged") : Loc.Get("ClipInputBlocked");
                    return (false, failMessage, string.Empty);
                }
            }
            await RestoreClipboardAsync(capture.Snapshot, capture.BeforeText);
            return (true, Loc.Get("ClipDone"), transformed);
        }
        finally { Gate.Release(); }
    }

    /// <summary>Pastes text into the given target (or the current foreground) window and restores the clipboard.</summary>
    public static async Task<(bool Ok, string Message)> InjectTextAsync(string text, IntPtr targetWindow = default)
    {
        await Gate.WaitAsync();
        try
        {
            if (!await WaitForModifiersReleasedAsync()) return (false, Loc.Get("ClipModifiersNotReleasedShort"));
            IntPtr target = targetWindow != IntPtr.Zero ? targetWindow : Native.GetForegroundWindow();
            if (target == IntPtr.Zero) return (false, Loc.Get("ClipNoForeground"));
            if (Native.GetForegroundWindow() != target) return (false, Loc.Get("ClipTargetChanged"));
            string? beforeText = GetClipboardText();
            ClipboardSnapshot snapshot = CaptureClipboard();
            if (!SetClipboardText(text))
            {
                await RestoreClipboardAsync(snapshot, beforeText);
                return (false, Loc.Get("ClipClipboardUnavailable"));
            }
            for (int i = 0; i < 6; i++)
            {
                if (GetClipboardText() == text) break;
                await Task.Delay(12);
            }
            await Task.Delay(25);
            if (Native.GetForegroundWindow() != target)
            {
                await RestoreClipboardAsync(snapshot, beforeText);
                return (false, Loc.Get("ClipTargetChanged"));
            }
            if (!await SendCtrlAsync(Native.VkV, target, 55))
            {
                await RestoreClipboardAsync(snapshot, beforeText);
                string failMessage = Native.GetForegroundWindow() != target ? Loc.Get("ClipTargetChanged") : Loc.Get("ClipInputBlocked");
                return (false, failMessage);
            }
            await Task.Delay(220);
            await RestoreClipboardAsync(snapshot, beforeText);
            return (true, string.Empty);
        }
        finally { Gate.Release(); }
    }
}
