using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace TypeFlow.App.Services;

internal static class Native
{
    public const int InputKeyboard = 1;
    public const uint KeyEventExtendedKey = 0x0001;
    public const uint KeyEventKeyUp = 0x0002;
    public const byte VkShift = 0x10;
    public const byte VkControl = 0x11;
    public const byte VkMenu = 0x12;
    public const byte VkLWin = 0x5B;
    public const byte VkRWin = 0x5C;
    public const byte VkHome = 0x24;
    public const byte VkEnd = 0x23;
    public const byte VkLeft = 0x25;
    public const byte VkRight = 0x27;
    public const byte VkA = 0x41;
    public const byte VkC = 0x43;
    public const byte VkV = 0x56;
    public const byte VkReturn = 0x0D;
    public const byte VkLButton = 0x01;
    public const byte VkMButton = 0x04;

    public const int WmHotkey = 0x0312;
    public const uint WmInputLangChangeRequest = 0x0050;
    public const uint KlfActivate = 0x0001;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct GUITHREADINFO
    {
        public uint cbSize;
        public uint flags;
        public IntPtr hwndActive;
        public IntPtr hwndFocus;
        public IntPtr hwndCapture;
        public IntPtr hwndMenuOwner;
        public IntPtr hwndMoveSize;
        public IntPtr hwndCaret;
        public RECT rcCaret;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct INPUTUNION
    {
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public MOUSEINPUT mi;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT
    {
        public uint type;
        public INPUTUNION U;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    public static extern uint MapVirtualKey(uint uCode, uint uMapType);

    [DllImport("user32.dll")]
    public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    [DllImport("user32.dll")]
    public static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    public static extern uint GetClipboardSequenceNumber();

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    public static extern IntPtr GetKeyboardLayout(uint idThread);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetClassName(IntPtr hWnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    public static extern bool GetGUIThreadInfo(uint threadId, ref GUITHREADINFO info);

    [DllImport("user32.dll")]
    public static extern bool ClientToScreen(IntPtr hWnd, ref POINT point);

    [DllImport("user32.dll")]
    public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr LoadKeyboardLayout(string pwszKLID, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW")]
    public static extern bool PlaySound(IntPtr dataPointer, IntPtr hModule, uint flags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr ShellExecute(IntPtr hwnd, string? operation, string file, string? parameters, string? directory, int showCommand);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern void SwitchToThisWindow(IntPtr hWnd, bool altTab);

    [DllImport("user32.dll")]
    public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    public static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool IsWindow(IntPtr hWnd);

    private static bool IsExtendedKey(byte virtualKey) =>
        virtualKey is VkHome or VkEnd or VkLeft or VkRight or 0x21 or 0x22 or 0x2D or 0x2E or 0x2C or 0x90;

    public static uint KeyFlags(byte virtualKey, bool keyUp) =>
        (keyUp ? KeyEventKeyUp : 0) | (IsExtendedKey(virtualKey) ? KeyEventExtendedKey : 0);

    public static INPUT KeyInput(byte virtualKey, bool keyUp) => new()
    {
        type = InputKeyboard,
        U = new INPUTUNION
        {
            ki = new KEYBDINPUT
            {
                wVk = virtualKey,
                wScan = (ushort)MapVirtualKey(virtualKey, 0),
                dwFlags = KeyFlags(virtualKey, keyUp),
                time = 0,
                dwExtraInfo = IntPtr.Zero
            }
        }
    };

    public static string GetWindowTitle(IntPtr hwnd)
    {
        var sb = new StringBuilder(512);
        return GetWindowText(hwnd, sb, sb.Capacity) > 0 ? sb.ToString() : string.Empty;
    }

    public static int ActiveLayoutLcid(IntPtr foregroundWindow)
    {
        if (foregroundWindow == IntPtr.Zero) return 0;
        uint threadId = GetWindowThreadProcessId(foregroundWindow, out _);
        if (threadId == 0) return 0;
        IntPtr hkl = GetKeyboardLayout(threadId);
        return (int)(hkl.ToInt64() & 0xFFFF);
    }

    public static bool IsEnglishLcid(int lcid)
    {
        try
        {
            return CultureInfo.GetCultureInfo(lcid).NativeName.Contains("English", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return lcid == 1033;
        }
    }
}
