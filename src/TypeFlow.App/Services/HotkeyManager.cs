using System.Windows.Interop;
using TypeFlow.App.Localization;
using TypeFlow.Core;

namespace TypeFlow.App.Services;

/// <summary>Registers the TypeFixer-style global hotkeys with the same IDs and WinForms-compatible key codes.</summary>
public sealed class HotkeyManager : IDisposable
{
    private const int ModNoRepeat = 0x4000;
    private const int OcrHotkeyId = 49145;

    private static readonly (string Key, Operation Operation, int Id)[] Bindings =
    {
        ("convert", Operation.ConvertLayout, 49151),
        ("talk", Operation.Talk, 49138),
        ("reverse", Operation.Reverse, 49137),
        ("case", Operation.UpperLower, 49140),
        ("webSearch", Operation.WebSearch, 49141),
        ("webTranslate", Operation.WebTranslate, 49142),
        ("qr", Operation.QrCode, 49144),
        ("saveSnippet", Operation.SaveSnippet, 49139),
        ("loadSnippet", Operation.LoadSnippet, 49143)
    };

    private readonly HwndSource _source;
    private readonly Dictionary<int, Operation> _operations = new();
    private readonly List<int> _registered = new();
    private readonly List<string> _failures = new();

    public IReadOnlyList<string> Failures => _failures;

    public HotkeyManager()
    {
        var parameters = new HwndSourceParameters("TypeFixerHotkeyWindow")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    public void Apply()
    {
        UnregisterAll();
        _failures.Clear();
        foreach (var (key, operation, id) in Bindings)
        {
            HotkeySetting setting = AppState.Settings.Hotkey(key);
            if (!setting.Enabled || setting.Combined == 0) continue;
            (uint mods, uint vk) = HotkeyCodec.ToWin32(setting.Combined);
            if (vk == 0) continue;
            if (Native.RegisterHotKey(_source.Handle, id, mods | ModNoRepeat, vk))
            {
                _registered.Add(id);
                _operations[id] = operation;
            }
            else
            {
                _failures.Add($"{UiText.OperationTitle(operation)} ({HotkeyCodec.Format(setting.Combined)})");
            }
        }

        HotkeySetting ocr = AppState.Settings.Hotkey("ocr");
        if (ocr.Enabled && ocr.Combined != 0)
        {
            (uint mods, uint vk) = HotkeyCodec.ToWin32(ocr.Combined);
            if (vk != 0)
            {
                if (Native.RegisterHotKey(_source.Handle, OcrHotkeyId, mods | ModNoRepeat, vk))
                    _registered.Add(OcrHotkeyId);
                else
                    _failures.Add($"{Loc.Get("OpOcrTitle")} ({HotkeyCodec.Format(ocr.Combined)})");
            }
        }
        if (_failures.Count > 0)
        {
            string separator = Loc.IsEnglish ? ", " : "، ";
            AppState.SetStatus(Loc.Format("StatusRegisterFailedPrefix", string.Join(separator, _failures)));
        }
    }

    public void UnregisterAll()
    {
        foreach (int id in _registered)
            Native.UnregisterHotKey(_source.Handle, id);
        _registered.Clear();
        _operations.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WmHotkey)
        {
            int id = wParam.ToInt32();
            if (_operations.TryGetValue(id, out Operation operation))
            {
                OperationRunner.RunFromHotkey(operation);
                handled = true;
            }
            else if (id == OcrHotkeyId)
            {
                if (System.Windows.Application.Current is App app)
                {
                    app.BeginOcrCapture();
                    handled = true;
                }
            }
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
