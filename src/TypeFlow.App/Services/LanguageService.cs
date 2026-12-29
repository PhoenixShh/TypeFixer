using System.Globalization;
using TypeFlow.Core;

namespace TypeFlow.App.Services;

/// <summary>Reads and switches the active keyboard layout (LCID) of the foreground window.</summary>
public static class LanguageService
{
    public static int ActiveLcid() => Native.ActiveLayoutLcid(Native.GetForegroundWindow());

    /// <summary>
    /// Switches the foreground window's input language without blocking the UI thread. Uses
    /// WM_INPUTLANGCHANGEREQUEST first, then falls back to the original Alt+Shift loop
    /// (TypeFixerHelper.DOAltShift) only when a matching layout is actually installed.
    /// </summary>
    public static async Task<bool> SwitchToAsync(int lcid, IntPtr targetWindow = default)
    {
        if (lcid <= 0) return false;
        IntPtr foreground = targetWindow != IntPtr.Zero ? targetWindow : Native.GetForegroundWindow();
        if (foreground == IntPtr.Zero) return false;
        int resolved = ResolveInstalledLcid(lcid);
        if (Native.ActiveLayoutLcid(foreground) == resolved) return true;
        if (Native.ActiveLayoutLcid(foreground) == lcid) return true;

        try
        {
            string klid = "0000" + resolved.ToString("X4", CultureInfo.InvariantCulture);
            IntPtr hkl = Native.LoadKeyboardLayout(klid, 0);
            if (hkl != IntPtr.Zero)
                Native.PostMessage(foreground, Native.WmInputLangChangeRequest, IntPtr.Zero, hkl);
            for (int i = 0; i < 10; i++)
            {
                await Task.Delay(15);
                int active = Native.ActiveLayoutLcid(foreground);
                if (active == resolved || active == lcid) return true;
            }
        }
        catch
        {
            // Fall through to the installed-layout check below.
        }

        // Never cycle installed layouts with Alt+Shift when the requested layout is not installed.
        if (!IsInstalled(resolved)) return false;
        for (int i = 0; i < 8; i++)
        {
            int active = Native.ActiveLayoutLcid(foreground);
            if (active == resolved || active == lcid) return true;
            SendAltShift();
            await Task.Delay(55);
        }
        int last = Native.ActiveLayoutLcid(foreground);
        return last == resolved || last == lcid;
    }

    private static List<int> InstalledLcids()
    {
        var result = new List<int>();
        try
        {
            foreach (System.Windows.Forms.InputLanguage language in System.Windows.Forms.InputLanguage.InstalledInputLanguages)
                result.Add(language.Culture.LCID);
        }
        catch { }
        return result;
    }

    private static int ResolveInstalledLcid(int lcid)
    {
        List<int> installed = InstalledLcids();
        if (installed.Count == 0 || installed.Contains(lcid)) return lcid;
        if (LanguageCatalog.IsEnglishLcid(lcid))
        {
            foreach (int id in installed)
                if (LanguageCatalog.IsEnglishLcid(id)) return id;
        }
        try
        {
            string two = CultureInfo.GetCultureInfo(lcid).TwoLetterISOLanguageName;
            foreach (int id in installed)
            {
                try
                {
                    if (string.Equals(CultureInfo.GetCultureInfo(id).TwoLetterISOLanguageName, two, StringComparison.OrdinalIgnoreCase))
                        return id;
                }
                catch { }
            }
        }
        catch { }
        return lcid;
    }

    private static bool IsInstalled(int lcid) => InstalledLcids().Contains(lcid);

    private static void SendAltShift()
    {
        Native.keybd_event(Native.VkMenu, 0, 0, UIntPtr.Zero);
        Thread.Sleep(15);
        Native.keybd_event(Native.VkShift, 0, 0, UIntPtr.Zero);
        Thread.Sleep(15);
        Native.keybd_event(Native.VkShift, 0, Native.KeyEventKeyUp, UIntPtr.Zero);
        Thread.Sleep(15);
        Native.keybd_event(Native.VkMenu, 0, Native.KeyEventKeyUp, UIntPtr.Zero);
    }
}
