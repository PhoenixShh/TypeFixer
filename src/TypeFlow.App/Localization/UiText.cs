using TypeFlow.App.Services;
using TypeFlow.Core;

namespace TypeFlow.App.Localization;

public static class UiText
{
    public static readonly (string Key, string TitleKey, string DescKey)[] HotkeyDefinitions =
    {
        ("convert", "OpConvertTitle", "HkConvertDesc"),
        ("reverse", "OpReverseTitle", "HkReverseDesc"),
        ("case", "OpCaseTitle", "HkCaseDesc"),
        ("webSearch", "OpSearchTitle", "HkSearchDesc"),
        ("webTranslate", "OpTranslateTitle", "HkTranslateDesc"),
        ("qr", "OpQrTitle", "HkQrDesc"),
        ("saveSnippet", "OpSaveSnippetTitle", "HkSaveDesc"),
        ("loadSnippet", "OpLoadSnippetTitle", "HkLoadDesc"),
        ("ocr", "OpOcrTitle", "HkOcrDesc"),
        ("talk", "OpTalkTitle", "HkTalkDesc")
    };

    public static string OperationTitle(Operation operation) => Loc.Get(operation switch
    {
        Operation.ConvertLayout => "OpConvertTitle",
        Operation.Reverse => "OpReverseTitle",
        Operation.UpperLower => "OpCaseTitle",
        Operation.WebSearch => "OpSearchTitle",
        Operation.WebTranslate => "OpTranslateTitle",
        Operation.QrCode => "OpQrTitle",
        Operation.SaveSnippet => "OpSaveSnippetTitle",
        Operation.LoadSnippet => "OpLoadSnippetTitle",
        Operation.Talk => "OpTalkTitle",
        _ => "OperationNone"
    });

    public static string HotkeyDisplay(HotkeySetting setting) =>
        setting.Enabled && setting.Combined != 0 ? HotkeyCodec.Format(setting.Combined) : Loc.Get("Disabled");

    public static string AboutText()
    {
        string version = Loc.IsEnglish ? AppInfo.Version : Loc.ToPersianDigits(AppInfo.Version);
        return Loc.Format("AboutText", version) + "\n\n" + Loc.Get("TermsText");
    }

    public static string TranslateLanguageName(string code) => LanguageCatalog.TranslationDisplayName(code, Loc.Current);
}
