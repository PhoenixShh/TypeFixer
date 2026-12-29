# شناسنامهٔ فایل‌ها و شواهد استخراج

این سند خروجی مرحلهٔ شناسایی استاتیک را ثبت می‌کند. همهٔ مسیرها نسبت به ریشهٔ پروژه هستند و فایل‌های اصلی دست‌نخورده در `work/original/TypeFixer5.exe` نگه‌داری می‌شوند.

## ۱. فایل نصبی اصلی

| ویژگی | مقدار |
|---|---|
| نام | `TypeFixer5.exe` |
| اندازه | ۱٬۶۳۸٬۹۲۱ بایت |
| SHA-256 | `2bd1bdbb480f90aaaba08d0468deced80a05551144f97af23d10055f1e6135b6` |
| نوع (file) | PE32 executable (GUI) Intel 386, Nullsoft Installer self-extracting archive |
| امضا | بدون امضای Authenticode (دایرکتوری Security غایب است) |

### یافته‌های PE (ابزار REA)

- معماری: PE32، machine `0x014c` (i386)، ۵ سکشن: `.text`، `.rdata`، `.data`، `.ndata` (خالی)، `.rsrc`.
- منابع: ۸ ورودی در زبان ۱۰۳۳: ۱ آیکون (type 3)، ۵ دیالوگ (type 5)، ۱ گروه آیکون (type 14)، ۱ مانیفست (type 24).
- ایمپورت‌ها: ۷ DLL و ۱۵۲ تابع (`KERNEL32` ۵۸، `USER32` ۶۲، `GDI32` ۸، `SHELL32` ۶، `ADVAPI32` ۱۰، `COMCTL32` ۴، `ole32` ۴).
- استریم داده پس از تصویر: از آفست `38912` به اندازهٔ `1600009` بایت، آنتروپی ۷٫۹۵، با امضای `DEADBEEF` و رشتهٔ `Nullsoft` (هدر NSIS).
- مانیفست داخلی: `Nullsoft Install System v2.51` با `requireAdministrator` (نصب نیازمند دسترسی ادمین).

## ۲. استخراج با 7-Zip 18.05

خروجی `7z l` نوع آرشیو را `Nsis`، متد `LZMA:23`، `Solid +`، `Headers Size = 13495`، `Embedded Stub Size = 38912`، `SubType = NSIS-2` گزارش کرد. محتوای استخراج‌شده در `work/extracted/installer/` (۱۲ فایل، ۱۱٬۱۷۶٬۱۵۳ بایت):

| فایل | اندازه (بایت) | SHA-256 | نقش |
|---|---:|---|---|
| `TypeFixer.exe` | ۲٬۴۸۶٬۲۷۲ | `510132e27653fe0afb8631847cbed72ec650100231acdcb297261ad7607df5fd` | برنامهٔ اصلی (.NET WinForms) |
| `TypeFixerSDK.dll` | ۱٬۰۴۰٬۳۸۴ | `7903628cc9b846bf255734001fbd45d0d230f21382d8525ef661b8509f18710a` | SDK موتور تبدیل زبان‌ها |
| `ThoughtWorks.QRCode.dll` | ۶٬۲۰۵٬۴۴۰ | `271a05ee1a203ca04bd8697a01aaa7617871cbd06000894d44207a1dc68d1224` | کتابخانهٔ QR (شخص ثالث) |
| `he-IL/TypeFixer.resources.dll` | ۱٬۱۸۳٬۷۴۴ | `b7ef898f864515f5a3e0887150ff11ec20c9d3513724fd6f176f755b8db6b328` | منابع فرهنگی عبری (סטטלייט) |
| `AutoRun.exe` | ۲۰٬۴۸۰ | `9e7112d2938f62b6a059c50e53fb97644fd7b3edf9f5e6173305cc0f0d2d986a` | ابزار اجرای خودکار/بررسی ادمین |
| `TypeFixer.exe.config` | ۸٬۶۸۳ | `51a0a561e1dbc997088b5d6cfe5afc04c11b3eb744f9a0efedbcdd3a6a74f9b0` | تنظیمات پیش‌فرض کاربر (Settings) |
| `ReadMe.txt` | ۴٬۴۷۰ | `aa268f0090ab5841f8296193e9a009bc19914034d73ceb4ac9565b3879e9bc66` | متن راهنما (UTF-16LE) |
| `Uninstall.exe` | ۴۱٬۹۱۶ | (در `work/extracted/installer/Uninstall.exe`) | حذف‌کنندهٔ NSIS |
| `$PLUGINSDIR/modern-wizard.bmp` | ۱۵۴٬۵۴۲ | | تصویر ویزارد |
| `$PLUGINSDIR/modern-header.bmp` | ۹٬۷۴۲ | | تصویر هدر |
| `$PLUGINSDIR/nsDialogs.dll` | ۹٬۷۲۸ | | پلاگین NSIS |
| `$PLUGINSDIR/System.dll` | ۱۰٬۷۵۲ | | پلاگین NSIS |

### خلاصهٔ `ReadMe.txt`

- عنوان `LANGOVER V 5`، سایت `http://www.TypeFixer.com`، توسعه‌دهنده **Oded Yehezkel**.
- نیازمندی: .NET Framework 2.0.
- کلیدهای معرفی‌شده: `F10` (اصلاح چیدمان)، `Shift+F10` (بزرگی/کوچکی)، `F6` (معکوس)، `Control+G` (جستجو در گوگل)، `Control+T` (ترجمه با گوگل)؛ امکان تغییر کلیدها از منو.
- رایگان (Freeware)، سلب مسئولیت بدون ضمانت، امکان donate، SDK برای توسعه‌دهندگان.

### تنظیمات پیش‌فرض در `TypeFixer.exe.config`

`VirtualHotKey=121`، `ReverseHotKey=117`، `UpperHotKey=65657`، `WebSearchHotKey=131143`، `WebTranslateHotKey=131156`، `QRCodeHotKey=131149`، `SnippetSaveHotKey=262211`، `SnippetLoadHotKey=262230`، `TalkHotKey=131153`، `SecondaryLang=-1`، `ToIgnoreEnglishWhenReverse=True`، `SleepTime=50` و ده‌ها تنظیم دیگر (بخش ۷ سند `03-application-analysis.md`).

## ۳. دیکامپایل

| فایل | نتیجه |
|---|---|
| `TypeFixer.exe` | دیکامپایل کامل با `ilspycmd` در `work/decompiled/TypeFixer/`؛ اسمبلی `TypeFixer 5.8.2.0`، CLR `v2.0.50727`، ۳ سکشن، ۹۲ TypeDef، ۱۵۱۷ MethodDef، ۴۲ ManifestResource، MVID `9c8a8d94-eaa6-4b9d-ad08-f94011542644`، EntryPoint `0x06000514` |
| `TypeFixerSDK.dll` | دیکامپایل کامل در `work/decompiled/TypeFixerSDK/`؛ ۸۸ فایل C#، ۴۳ کلاس `LangConvertor_*`، جدول عظیم `SubFullLang.cs` (۱٫۶۷ مگابایت) با ۲۰۶ متد `GetLang_hs<LCID>` و ۳۹٬۳۴۶ نگاشت |
| `AutoRun.exe` | دیکامپایل در `work/decompiled/AutoRun/`؛ نوشتن/حذف مقدار `TypeFixer` در `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run` و بررسی نقش Administrator |
| `ThoughtWorks.QRCode.dll` | کتابخانهٔ شخص ثالث QR (تولید ماتریس QR) |
| `he-IL/TypeFixer.resources.dll` | منابع ترجمهٔ عبری فرم‌ها |

فهرست کامل فایل‌های دیکامپایل‌شده در `work/decompiled/` و گزارش‌های میانی در `work/notes/` است.
