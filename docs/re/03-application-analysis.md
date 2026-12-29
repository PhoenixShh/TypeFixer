# تحلیل برنامهٔ اصلی (TypeFixer 5.8.2)

منبع این سند: دیکامپایل کامل `TypeFixer.exe`، `TypeFixerSDK.dll` و `AutoRun.exe` در `work/decompiled/` (با `ilspycmd` 11.3) و داده‌های `TypeFixer.exe.config`. هر ادعا با نام نوع/متد در کد اصلی قابل پیگیری است.

## ۱. شناسنامه و نقطهٔ ورود

- اسمبلی `TypeFixer` نسخهٔ `5.8.2.0`، CLR `v2.0.50727` (NET Framework 2.0)، WinForms، AnyCPU.
- `TypeFixer.UI.Program.Main`:
  - `install`: بازنشانی تنظیمات کاربر (`TypeFixerSettings.Default.Reset()`) و کشتن نمونهٔ دیگر.
  - `uninstall`: باز کردن `http://www.TypeFixer.com/Uninstall.html` و کشتن نمونه.
  - `automation`: راه‌اندازی `Automation.Instance.Init()` (حالت خودکارسازی SDK).
  - قفل تک‌نمونه با نام `TypeFixer50`؛ در صورت تکراری بودن، فرم `FrmExeAlreadyRun` نمایش داده می‌شود.
  - خطاهای پیکربندی: حذف/بازسازی فایل کانفیگ و پیام راهنما؛ خطای فرهنگ منطقه: پیام تنظیم Region به English (United States).
- `SettingModes` پیش‌فرض: `VkRunTimeMode = FromGenerateCode`، `SelectedUnicodeLangControlPanel = NONE`، `ApplicationWorkMode = ReleaseWorkMode`.

## ۲. نقشهٔ کلاس‌های کلیدی

| کلاس/فایل | وظیفه |
|---|---|
| `TypeFixer.UI.FrmMain` | فرم اصلی مخفی/سینی: تری‌آیکون، منوی راست‌کلیک، ثبت میانبرها، `WndProc` برای `WM_HOTKEY`، چرخهٔ عمر، اجرای خودکار، اسپلش، به‌روزرسانی |
| `TypeFixer.BIS.Infra.TypeFixerHelper` | اجرای عملیات متنی: کپی/چسباندن، انتخاب خط، تبدیل، تغییر چیدمان، QR، قطعه‌ها، Nikud، وب |
| `TypeFixer.BIS.WebHelper` | ساخت نشانی‌های وب (جستجو/ترجمه از طریق `TypeFixer.com/redirect.asp`)، بررسی اتصال با DNS گوگل، `mailto`، بررسی به‌روزرسانی |
| `TypeFixer.BIS.HotKeyHelper` / `HotKeyItem` / `FrmSelectHotKey` / `HotKeyUc` | کدگذاری ترکیب کلید به عدد صحیح (`Keys` WinForms + پرچم‌های Shift/Ctrl/Alt)، ثبت/حذف `RegisterHotKey`، انتخاب کلید |
| `TypeFixer.FrmLeftClickMenuDlg` | «صفحهٔ اصلی» با کلیک چپ روی آیکون سینی: روشن/خاموش، فهرست میانبرها، جعبه‌های جستجو/ترجمه، دکمه‌های دستی/تنظیمات/راهنما/دونیت/VIP، انیمیشن پرواز به سینی |
| `TypeFixer.UI.KeyBoardIndicatorsUC` | نشانگرهای CAPS/NUM/INSERT/SCROLL/زبان فعال/وضعیت L-O با تایمر |
| `TypeFixer.UI.FrmSmallArea` | نوار کوچک شناور (`WS_EX_NOACTIVATE`-گونه) با همان نشانگرها و دکمه‌های یادداشت/Nakdan |
| `TypeFixer.LangMarkerMgr` + `frmLangMarker` | نمایش کد زبان کنار مکان‌نما پس از کلیک چپ (با `GetGUIThreadInfo`) |
| `TypeFixer.ClapRec` | تشخیص دو دست‌زدن با `System.Speech.Recognition` (رویداد `AudioLevelUpdated`) و خواندن متن با `SpeechSynthesizer` |
| `TypeFixer.UI.QRCODEFRM` | نمایش QR با `ThoughtWorks.QRCode` |
| `TypeFixer.UI.FrmSavedNotes` / `MyNotePad` | فهرست و ویرایش قطعه‌ها؛ دفترچهٔ پیش‌نویس |
| `TypeFixer.UI.FrmOptions` / `FrmAdvOptions` / `FrmSelectHotKey` | تنظیمات اصلی و پیشرفته و انتخاب میانبر |
| `TypeFixer.UI.FrmManual` | عملیات دستی (تبدیل، معکوس، بزرگی/کوچکی، دونیت/جستجو/ترجمه، شمارنده، Gibrish) |
| `TypeFixer.UI.FrmRunFirstTime*` / `FrmSplashScreen` / `FrmExeAlreadyRun` | اولین اجرا و اسپلش |
| `TypeFixer.UI.FrmAbout` / `FrmHelp` / `FrmTerms` / `FrmFeedBack` / `FrmRecommendIt` / `FrmDonateAfterLongUse` / `FrmVIP` / `FrmHowGetVIPCode` / `FrmTranslateDlg` / `FrmTranslateSetLanguage` | درباره، راهنما، شرایط، بازخورد، معرفی به دوست، دونیت/VIP، دیالوگ ترجمه |
| `TypeFixer.SDK.TypeFixerFactory` | ساخت مبدل زبان بر اساس `CultureInfo` |
| `TypeFixer.SDKCommon.Common.SubFullLang` / `FullLang` | جدول‌های ۲۰۶ زبان (نگاشت کاراکتر کلید انگلیسی به زبان مقصد) |
| `TypeFixer.SDKCommon.Langs.LangConvertor_*` | مبدل‌های عمومی و ۴۳ مبدل ویژهٔ زبان‌ها |

## ۳. جریان یک عملیات (مثلاً F10)

1. `WM_HOTKEY` روی `FrmMain.WndProc` (شناسه‌های 49151، 49138، 49137، 49140–49144، 49139) دریافت می‌شود؛ کلیدهای Ctrl/Alt گیرکرده با `keybd_event` رها می‌شوند.
2. `DoRunOperationByWorkKeyMode` آیکون تری را عوض می‌کند و `TypeFixerHelper.RunConvertVirtualLang` را صدا می‌زند.
3. `TypeFixerHelper` زبان فعال پنجره را از `GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow()))` می‌خواند. اگر انگلیسی نباشد، مبدل همان زبان ساخته و جایگزین می‌شود؛ در غیر این صورت مبدل زبان دوم ذخیره‌شده استفاده می‌شود. سپس `SetIsActiveWindowLangEnglish()` وضعیت را ثبت می‌کند.
4. `beforeConvert`: ذخیرهٔ متن قبلی کلیپ‌بورد، پاک‌کردن آن، ارسال `Ctrl+C`، خواندن متن انتخاب‌شده. اگر متن خالی بود `SelectLine` اجرا می‌شود:
   - Word: `Home`، `Shift+End` و برای زبان فعال یک `Shift+Left/Right` اضافه؛
   - Excel و Adobe: `Ctrl+A`؛
   - سایر برنامه‌ها: `Home` سپس `Shift+End`.
5. تبدیل با `ConvertVirtualString` (یا `ConvertReverseString` / `ConvertUpperLowerString`) انجام می‌شود.
6. `afterConvert`: قرار دادن متن تبدیل‌شده در کلیپ‌بورد، ارسال `Ctrl+V`، سپس بازگرداندن متن اصلی کلیپ‌بورد. برای Excel/OpenOffice/Adobe مسیرهای خاص (Alt+Shift برای هماهنگی زبان، `SendKeys`) وجود دارد؛ برای Excel پیش از کپی `Ctrl+Enter` فرستاده می‌شود.
7. در تبدیل چیدمان، `DOAltShift` تا ۱۰ بار `Alt+Shift` می‌فرستد تا زبان فعال پنجره به مقصد برسد (انگلیسی → زبان دوم، یا برعکس).
8. اگر `SoundEnable` روشن باشد، فایل WAV انتخابی از منابع توکار پخش می‌شود (`Sound.PlayWavResource`).

عملیات دیگر: `RunConvertReverseLang`، `RunConvertUpperLowerLang`، `RunConvertWebSearchLang` (باز کردن `TypeFixer.com/redirect.asp?...`)، `RunConvertWebTranslateLang` (همان با حالت ترجمه؛ در نبود متن پنجرهٔ ترجمه)، `RunTextToQRCODE`، `RunTextToSaveNewNote` (پرسش تأیید و افزودن به `TypeFixerSnippet.txt` با تبدیل خطوط جدید به `[|]`)، `RunLoadSaveNoteWindows`، `RunTalkText` (خواندن متن با صدا)، `RunNikud` (درج اعراب عبری با کلیدهای ترکیبی چیدمان عبری).

## ۴. موتور تبدیل زبان (TypeFixerSDK)

### ۴.۱ ساخت مبدل

`TypeFixerFactory.CreateLC(CultureInfo)`:
1. نام فرهنگ را به `LangConvertor_<name>` (با `-` → `_`) تبدیل می‌کند؛ مثلاً `fa-IR` → `LangConvertor_fa_IR`.
2. اگر نبود، دو حرف اول (`fa`) را امتحان می‌کند.
3. اگر نبود، دو حرف اول را با `xxx` جایگزین می‌کند (`xxx_IN` برای زبان‌های هندی بدون کلاس اختصاصی).
4. در نهایت `LangConvertor_default`.
5. `Init` مبدل: `m_secondaryLang = LCID`، `m_primareyLang = 1033` (انگلیسی)، `m_GeneratedprimareyVKList = SubConvertorGenerator.Instance.GetSubConverterByLangID(LCID)` که از `FullLang.GetLang` (بازتاب به `SubFullLang.GetLang_hs<LCID>`) می‌آید.

هر جدول نگاشت `char → char` از ۲۵۶ کاراکتر تولید شده بود: کاراکتر i روی چیدمان انگلیسی (چیدمان فیزیکی کلید) به کاراکتر متناظر روی چیدمان زبان مقصد. ۲۰۶ جدول با مجموع ۳۹٬۳۴۶ جفت در `SubFullLang.cs` وجود دارد (از جمله ۱۰۶۵ برای فارسی).

### ۴.۲ الگوریتم `convertVirtualStringInternal`

برای هر کاراکتر `c2` در متن (خروجی: `text` و `text3` برای جفت‌کاراکتر):

- `flag = AllCharsInUpperCase(text)` (۱۰۰ کاراکتر اول).
- `flag2 = isEnglishChar(next) || next == ' '`.
- `flag3 = !ToIgnoreUpperCaseChar` (در حالت `m_isMainLC=true`).
- اگر `m_notReplacedList` شامل `c2` باشد یا (`!flag2 && IsUpper(c2) && !flag3 && !flag`) → کاراکتر بدون تغییر می‌ماند.
- وگرنه `rr = getRecursiveRealChar(text, i)` (نزدیک‌ترین حرف: قبلی اگر حرف باشد، وگرنه بعدی).
- `IsEnglish(rr) = isEnglishChar(rr) && clueForEnglish()`. `clueForEnglish` پیش‌فرض `true` است (فارسی، عربی، عبری، روسی، تایلندی، هندی، Gibrish و…) و برای آلمانی، فرانسوی، اسپانیایی، مجاری، رومانیایی، ترکی، لهستانی و… مقدار `m_isActiveWindowLangEnglish` را برمی‌گرداند.
- اگر `!IsEnglish(rr)` (متن غیرانگلیسی است، پس مقصد انگلیسی است):
  - اگر `c2` در `secondaryReplacedList_CapsWithShift` باشد: `CapsLock ? ... : getPrimaryBySecondaryKey(c2)`؛
  - وگرنه اگر در `secondaryReplacedList` باشد: نگاشت معکوس؛
  - وگرنه `virtualToRealChar(c2, secondary, 1033)` (نگاشت جدول یا API).
- اگر `IsEnglish(rr)` (متن انگلیسی است، پس مقصد زبان دوم):
  - `primaryReplacedList_CapsWithShift` → مقدار (با CapsLock)،
  - `doublePrimaryReplacedList` → رشتهٔ دوکاراکتری (مثلاً `b → لا` در عربی، `# → ्र` در هندی)،
  - `primaryReplacedList` → نگاشت مستقیم،
  - وگرنه: `upper = IsUpper(c2)`؛ `c = virtualToRealChar(c2, 1033, secondary, shift=false, caps=upper)`؛ اگر `upper` بود `c = char.ToUpper(c)`.
- در حالت `VkRunTimeMode = FromGenerateCode` (پیش‌فرض) `virtualToRealChar` فقط جدول را می‌خواند: اگر کلید در جدول بود مقدار، وگرنه اگر مقدار در جدول بود کلید (یا حروف کوچک کلید)، وگرنه خود کاراکتر.
- در حالت `FromRealAPI` (تنظیم `chkVirtualFromWindows`) همان نگاشت با `ActivateKeyboardLayout`/`VkKeyScan`/`ToUnicode`/`SetKeyboardState` انجام می‌شود.

### ۴.۳ فهرست‌های جایگزینی

`fillReplacedLists` به ترتیب: `fillSimulatedVkList`، `fillNotReplacedList`، `fillPrimareyReplacedList`، `fillSecondaryReplacedList`، `fillDouble_PrimareyReplacedList`، `fillPrimareyReplacedListCapsWithShift`، `fillSecondaryReplacedListCapsWithShift`.

- فهرست پایهٔ اولیه ۱۸ نشانهٔ `~ ! @ # $ % ^ & * ( ) _ + " : / < >` را از جدول به فهرست اصلی اضافه می‌کند.
- فهرست ثانویه از معکوس‌کردن مقادیر فهرست اصلی ساخته می‌شود (نخستین کلید با مقدار برابر).
- مبدل‌های ویژه، به‌ترتیب `FillPrimary` و `FillSecondary` را override می‌کنند:

| مبدل | override اصلی | override ثانویه | double |
|---|---|---|---|
| `fa_IR` |: | `،→T`، `آ→H` |: |
| `ar` |: | `ظ→/` | `b→لا` |
| `he_IL` | `/→.`، `w→'`، `?→?`، `’→,` | `.→/`، `'→w`، `?→?` |: |
| `ru_RU` | `:→Ж`، `/→.`، `~→Ё`، `@→"`، `#→№`، `?→,` | `Ж→:`، `.→/`، `Ё→~`، `"→@`، `№→#`، `,→?` |: |
| `de` | `z↔y`، `[→ü`، `]→+`، `;→ö`، `'→ä`، `<→;`، `>→:`، `/→-`، `?→_`، `~→°`، `@→"`، `#→§`، `^→&`، `&→/`، `*→(`، `(→)`، `)→=`، `-→ß`، `\→#`، `{→Ü`، `}→*`، `:→Ö`، `"→Ä`، `|→'` | معکوس پایه |: |
| `es` | `[→´`، `]→+`، `;→ñ` سپس `;→Ñ` (نهایی)، `'→{`، `/→-` | `´→[`، `+→]`، `ñ→;`، `Ñ→;`، `{→'`، `-→/` |: |
| `fr` | `m→,`، `a↔q`، `A↔Q`، `z↔w`، `Z↔W` | `M→:`، `!→/`، `:→.`، `,→m`، `a↔q`، `A↔Q`، `z↔w`، `Z↔W` |: |
| `hu_HU`، `ro_RO` | `z↔y`، `Z↔Y` | همان |: |
| `th_TH` | ده‌ها نگاشت حروف/نشانه + `n→\u0e37` |: |: |
| `hi_IN` / `xxx_IN` | `# $ & ^ % → \0`، `/→य` |: | `#→\u094dर` |

### ۴.۴ معکوس‌سازی و بزرگی/کوچکی

- `ConvertReverseString`: متن را با `\r\n` به خطوط می‌شکند، هر خط را با `reverseChars` برعکس می‌کند (گروه‌های حروف انگلیسی اگر `ToIgnoreEnglishWhenReverse=true` باشد حفظ می‌شوند و اعداد و `-` جدا می‌شوند)، خط‌های خالی `\r\n` می‌گیرند، در انتها `(` و `)` جابه‌جا می‌شوند.
- `ConvertUpperLowerString`: اگر اولین کاراکتر کوچک باشد کل متن `ToUpper`، اگر بزرگ باشد `ToLower`، وگرنه رشتهٔ خالی (مثلاً متن فارسی خروجی خالی می‌دهد).

### ۴.۵ زبان‌های دوم

`TypeFixerHelper.getSecondaryLang`:
- اگر فقط یک زبان ورودی نصب باشد همان؛
- اگر چند زبان باشد و `SecondaryLang` ذخیره‌شده در زبان‌های نصب‌شده باشد همان؛
- وگرنه اولین زبان نصب‌شده غیر از انگلیسی (LCID 1033)؛
- در نبود نتیجه `null` → `LangConvertor_Gibrish`.

## ۵. میانبرها و کدگذاری

`HotKeyUc` ترکیب را به عدد `Keys` وین‌فرمز تبدیل می‌کند: `Shift=0x10000`، `Control=0x20000`، `Alt=0x40000` + کد کلید (F1..F12 = ۱۱۲..۱۲۳، A..Z = ۶۵..۹۰، 0..9 = ۴۸..۵۷). مقادیر پیش‌فرض و شناسه‌های `RegisterHotKey`:

| عملیات | مقدار `Combined` | کلید | شناسه |
|---|---:|---|---:|
| تبدیل چیدمان (`VirtualLangKey`) | 121 | F10 | 49151 |
| خواندن متن (`TalkLangKey`) | 131153 | Ctrl+Q | 49138 |
| معکوس (`ReverseLangKey`) | 117 | F6 | 49137 |
| بزرگی/کوچکی (`UpperLowerLangKey`) | 65657 | Shift+F10 | 49140 |
| جستجوی وب (`WebSearchHotKey`) | 131143 | Ctrl+G | 49141 |
| ترجمهٔ وب (`WebTranslateHotKey`) | 131156 | Ctrl+T | 49142 |
| کد QR (`QRCodeKey`) | 131149 | Ctrl+M | 49144 |
| ذخیرهٔ قطعه (`SaveNewNote`) | 262211 | Alt+C | 49139 |
| فهرست قطعه‌ها (`LoadNewNote`) | 262230 | Alt+V | 49143 |

## ۶. تنظیمات (`TypeFixer.TypeFixerSettings`)

| تنظیم | پیش‌فرض | معنا |
|---|---|---|
| `VirtualHotKey` / `VirtualHotKeyIsEnabled` | 121 / True | میانبر و فعال‌بودن تبدیل چیدمان |
| `ReverseHotKey` / `...IsEnabled` | 117 / True | معکوس‌سازی |
| `UpperHotKey` / `...IsEnabled` | 65657 / True | بزرگی/کوچکی |
| `WebSearchHotKey` / `...IsEnabled` | 131143 / True | جستجوی وب |
| `WebTranslateHotKey` / `...IsEnabled` | 131156 / True | ترجمهٔ وب |
| `QRCodeHotKey` / `...IsEnabled` | 131149 / True | کد QR |
| `SnippetSaveHotKey` / `...IsEnabled` | 262211 / True | ذخیرهٔ قطعه |
| `SnippetLoadHotKey` / `...IsEnabled` | 262230 / True | فهرست قطعه‌ها |
| `TalkHotKey` / `TalkHotKeyIsEnabled` | 131153 / False | خواندن متن (VIP) |
| `SecondaryLang` | −1 (کشف خودکار) | LCID زبان دوم |
| `ToIgnoreUpperCaseChar` | False (بعد از Init برای فارسی True) | نادیده‌گرفتن بزرگی حروف |
| `ToIgnoreEnglishWhenReverse` | True | حفظ واژه‌های انگلیسی در معکوس |
| `IsMouseEnable` / `MiddleMouseButtonOperation` | False / 10 | ماشهٔ دکمهٔ وسط ماوس |
| `IsClapsEnable` / `ClapsOperation` / `TimeBetweenClaps` / `ClapsVolumeTreshold` | False / 10 / 7 / 8 | تشخیص دو دست‌زدن |
| `SoundEnable` / `SoundName` | False / `sound3` | پخش صدا از `sound1..3` |
| `ShowSplash` | True | نمایش اسپلش |
| `ToRunAtStartUp` | False | اجرای خودکار |
| `IsFirstTimeUsage` | True | راه‌انداز اولین اجرا |
| `MenuLanguage` | −1 (کشف از `IsHafuch`) | زبان منو (1033 یا 1037) |
| `TranslateToLang` / `TranslateFromLang` / `...ID` / `TranslateModeBetweenLangs` | `NONE` / `NONE` / 0 / True | تنظیم ترجمه |
| `chkVirtualFromWindows` | False | استفاده از Windows API به‌جای جدول |
| `chkShowCurrentLanguageMarker` | False | نشانگر زبان کنار مکان‌نما |
| `showSmallArea` / `showSmallAreaLocation` | False / `0,0` | نوار کوچک نشانگرها |
| `Nikud_AutoMoveEnabled` / `Nikud_AutoMoveDirection` | True / Left | حرکت خودکار پس از Nikud |
| `SpecialClient_A` | False | حالت «Reverse MOD B» برای کلاینت خاص |
| `VIPMode` / `DaysForDonateMessage` / `DonateMsgApear` / `LastUpdateMsgDateTime` | `NONE111` / 4 / False / 2008-01-01 | بخش‌های VIP/دونیت/به‌روزرسانی |
| `SleepTime` (application setting) | 50 | تأخیر بعد از `Ctrl+C` |

مسیر دادهٔ کاربر در نسخهٔ اصلی:
- `%LOCALAPPDATA%\TypeFixer.com\Data\TypeFixerSnippet.txt` (قطعه‌ها با جداکنندهٔ `[|]`)
- `%LOCALAPPDATA%\TypeFixer.com\Data\TypeFixerDraftMyNotes.txt` (پیش‌نویس)
- `%LOCALAPPDATA%\TypeFixer.com\TypeFixer.exe_Url_<hash>\5.8.2.0\user.config` (مقادیر کاربر)

## ۷. سرویس‌های آنلاین و حریم خصوصی

- `WebHelper` همهٔ جستجو/ترجمه‌ها را از `http://www.TypeFixer.com/redirect.asp?SiteID=...` (HTTP بدون TLS) رد می‌کند؛ بررسی به‌روزرسانی: `checkversion.asp`؛ اتصال: DNS گوگل؛ بازخورد/معرفی: `mailto:`؛ دونیت/VIP/انجمن/SDK: لینک به سایت اصلی.
- کد VIP به‌صورت ثابت `"13580"` در `FrmLeftClickMenuDlg.checkForValidVIPcode` قرار دارد و حالت VIP گرمایش انجام می‌دهد (خواندن متن با صدا، فعال‌سازی میانبر Talk).
- برنامه متن انتخابی را از طریق کلیپ‌بورد می‌خواند و پس از عملیات بازمی‌گرداند؛ برای «دست‌زدن» از `System.Speech.Recognition` استفاده می‌کند (میکروفون فقط با فعال‌سازی صریح).
- هیچ دانلود/به‌روزرسانی خودکار دودویی مشاهده نشد؛ به‌روزرسانی فقط صفحهٔ وب باز می‌کند.
- نقاط ضعف: نصب per-machine با `requireAdministrator`، نوشتن در HKLM برای اجرای خودکار، لینک‌های HTTP، و نبود TLS در سرویس‌های قدیمی.
