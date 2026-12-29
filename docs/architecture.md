# معماری TypeFixer

## ۱. نمای کلی

```
TypeFlow.slnx
├─ src/TypeFlow.Core   (net10.0)        موتور و دادهٔ خالص، بدون وابستگی UI
└─ src/TypeFlow.App    (net10.0-windows10.0.19041.0, WPF + WinForms + WinRT)  سرویس‌ها، پنجره‌ها، میانبرها
```

هسته مستقل و آزمون‌پذیر است؛ اپ لایهٔ نازک ویندوزی (میانبر سراسری، کلیپ‌بورد، سینی، رجیستری، SAPI، میکروفون) را فراهم می‌کند. فضای نام‌های داخلی `TypeFlow.*` نام فنی لایه‌ها هستند؛ نام محصول و اسمبلی خروجی `TypeFixer` است.

## ۲. TypeFlow.Core

| فایل | مسئولیت |
|---|---|
| `KeyboardMaps.cs` | بارگذاری تنبل `keyboard-maps.json.gz` و `inverse-probes.json.gz` از منابع جاسازی‌شده؛ `Preload` برای گرم‌کردن پس‌زمینه |
| `LanguageCatalog.cs` | مرجع واحد زبان‌های دوم (فارسی، عربی، اسپانیایی، فرانسه، آلمانی، ترکی، روسی) و مقصدهای ترجمه |
| `LayoutConverter.cs` | موتور تبدیل چیدمان (`ConvertVirtual`، `ConvertReverse`، `ConvertUpperLower`، حالت اختیاری WinAPI) با نقشه‌های فقط‌خواندنی و مسیر سریع `StringBuilder` |
| `Models.cs` | `Operation`، `AppSettings` (زبان رابط، `ShowDesktopNotifications`، `FontScale` ۰٫۸۵–۱٫۳۰، همگام‌سازی، AI، حافظهٔ پنجره‌ها، میانبرها)، `HotkeySetting`، `HotkeyCodec`، `TextStats`، `TextFlow`، `WebLinks` |
| `Stores.cs` | `AppPaths` (`%LOCALAPPDATA%\TypeFixer` یا `--data`/`data` پرتابل)، `SettingsStore` (JSON اتمیک + پشتیبان `.corrupt` + sanitize)، `SnippetStore` (خطی با `[|]`)، `AtomicFile` |
| `BackupService.cs` | پشتیبان `.tfbak` با `typefixer-backup`، AES-256-GCM + PBKDF2 یا DPAPI، GZip، اعتبارسنجی و صفرکردن بافرهای حساس |
| `UpdateService.cs` | مانیفست `update.json`، امضای RSA-PSS با کلید پین‌شده، `SemVer`، allowlist میزبان‌ها، دانلود با SHA-256 و سقف حجم، Mark-of-the-Web |
| `OcrCatalog.cs`، `OcrPreprocess.cs`، `OcrScoring.cs` | نگاشت زبان‌های Tesseract و Windows OCR، پیش‌پردازش تصویر، امتیازدهی و انتخاب کاندید |
| `BatchConversion.cs` | تبدیل دسته‌ای فایل‌های متنی/زیرنویس با تشخیص کدگذاری، حفظ SRT/VTT و جلوگیری از خروج از مسیر |
| `StartupArgs.cs` | ساخت/تفسیر مقدار Run ویندوز و آرگومان `--startup` |
| `Firebase/FirebaseConfig.cs` | خواندن metadataهای Firebase و اعتبارسنجی؛ نبود config یعنی قابلیت‌های ابری خاموش |
| `Firebase/FirebaseAuth.cs` | ورود Google با OAuth loopback + PKCE، تبادل کد، ورود Firebase Identity Toolkit، تازه‌سازی نشست؛ ارسال بهترین‌تلاش `X-Firebase-AppCheck` و retry یک‌باره |
| `Firebase/FirebaseAppCheck.cs` | تبدیل توکن دیباگ App Check به توکن کوتاه‌عمر با کش TTL؛ مشترک بین AI، Auth و Firestore |
| `Firebase/FirestoreRestClient.cs` | GET/commit فایربیس‌استور با Bearer ID token و هدر اختیاری App Check |
| `Firebase/SyncService.cs` | همگام‌سازی E2E: رمزنگاری محلی، manifest و chunkها، merge، سیاست جای‌گذاری و rollback |
| `Firebase/AiService.cs` | پرووایدرهای AI: Firebase AI Logic (حساب Google)، تابع ابری، Gemini/OpenAI-compatible (BYOK)، Ollama و پرووایدرهای کاستوم |

## ۳. TypeFlow.App

| سرویس/پنجره | مسئولیت |
|---|---|
| `App.OnStartup` | تجزیهٔ آرگومان‌ها → `AppState.Initialize` → تم/زبان/فونت → قفل تک‌نمونه و رویداد `TypeFixer.ShowMainWindow.v1` → سرویس سینی و میانبرها → `MainWindow` → تایمر پایش ورودی → نمایش پنجره (یا در `--startup` فقط ماندن در سینی بدون Splash/Welcome) |
| `StartupService` | ثبت/حذف مقدار `TypeFixer` در `HKCU\...\Run` با `--startup`، به‌روزرسانی ورودی فعلی و حذف ورودی کهنه |
| `AppState` | تنظیمات، متن‌ها، کش مبدل‌ها، رویدادها و `SetStatus`؛ نمایش `TrayToast` فقط اگر `ShowDesktopNotifications` روشن باشد و پنجرهٔ اصلی باز نباشد |
| `MainWindow` | چیدمان ۱۱۲۰×۷۲۰: میز کار متن، جستجو/ترجمه، ابزارهای بیشتر (تبدیل دسته‌ای، OCR، پشتیبان‌گیری، به‌روزرسانی، حساب و همگام‌سازی، دستیار AI) به‌صورت شبکهٔ ۳×۲ زیر جستجو/ترجمه، ستون میانبرها، و `StatusBar` پایین؛ بستن پنجره آن را در سینی پنهان می‌کند |
| `SettingsWindow` | شش تب (عملیات و میانبرها، زبان و تبدیل، رابط، داده و به‌روزرسانی، ماشه‌ها، پیشرفته) شامل چک‌باکس «اعلان‌های دسکتاپ» |
| `CloudWindow`، `CloudService` | ورود Google، همگام‌سازی دستی/خودکار، مدیریت کلیدها و پرووایدرهای AI، نمایش خطای قابل‌اقدام |
| `HotkeyManager` | پنجرهٔ مخفی `HwndSource` و `RegisterHotKey` برای ۹ عملیات سراسری + میانبر اختیاری خواندن متن |
| `ClipboardService` | نگه‌داری همهٔ فرمت‌های کلیپ‌بورد، `Ctrl+C`/`Ctrl+V` با `SendInput`، بررسی مالکیت پنجرهٔ مقصد و بازگردانی امن |
| `OperationRunner` | اجرای عملیات از میانبر/سینی/دکمه/ماشه با محافظ بازورودی و پیام‌های محلی‌شده |
| `TrayService`، `TrayToast` | آیکون و منوی سینی؛ اعلان گوشهٔ راست ویندوز (قابل خاموش‌کردن در تنظیمات) |
| `LanguageService` | تغییر زبان فعال با `WM_INPUTLANGCHANGEREQUEST` و fallback `Alt+Shift` فقط در صورت نصب بودن مقصد |
| `TrayToast`/`TrayService` | اعلان‌های عملیات و balloonهای سینی، هر دو تابع `ShowDesktopNotifications` |
| `IndicatorsWindow`، `LanguageMarkerWindow` | نوار نشانگرها و نشانگر زبان کنار مکان‌نما |
| `WelcomeWindow`، `InfoWindow`، `SnippetsWindow`، `QrWindow`، `OcrWindow`، `BatchWindow`، `BackupWindow`، `UpdateWindow`، `AiWindow` | پنجره‌های ابزار؛ Help/About با اندازهٔ ثابت ۷۲۰×۵۸۰ |

## ۴. چرخهٔ عمر

- اجرای عادی: پنجرهٔ اصلی نمایش داده می‌شود؛ Splash (در صورت فعال بودن) و Welcome (فقط بار اول).
- اجرای خودکار ویندوز: `--startup` باعث می‌شود پنجره ساخته شود ولی نمایش داده نشود؛ آیکون سینی، میانبرها، ماشه‌ها و بررسی پس‌زمینهٔ به‌روزرسانی فعال‌اند.
- اجرای دستی دوباره: نمونهٔ دوم رویداد `TypeFixer.ShowMainWindow.v1` را سیگنال می‌دهد و خارج می‌شود؛ نمونهٔ اول پنجره را نمایش می‌دهد/فعال می‌کند. نمونهٔ دوم با `--startup` بی‌صدا خارج می‌شود.
- بستن پنجره: فقط `Hide()`؛ خروج کامل از منوی سینی (`ExitApp`) سرویس‌ها، mutex و رویدادها را آزاد می‌کند.
- حالت‌های `--render`، `--self-test` و `--ocr-test` مسیرهای جداگانه‌ای برای تصویربرداری/آزمون دارند.

## ۵. امنیت و کاهش سطح حمله

- برنامه تلمتری ندارد. شبکه فقط در این مسیرها استفاده می‌شود: باز کردن مرورگر برای جستجو/ترجمه، بررسی/دانلود به‌روزرسانی از GitHub با allowlist و HTTPS، و در صورت فعال‌سازی صریح: ورود Google، همگام‌سازی Firestore، AI Logic/تابع ابری، و پرووایدر AI انتخاب‌شده.
- OCR، تبدیل‌ها، پشتیبان‌گیری و TTS محلی‌اند. کلیدهای BYOK با DPAPI در `ai-key-<id>.bin` نگه داشته می‌شوند و نشست Firebase با DPAPI در `firebase-session.bin` ذخیره می‌شود.
- `update.json` با RSA-PSS امضا و SHA-256 بسته بررسی می‌شود؛ کلید خصوصی فقط در Secret/فایل محلی است.
- تابع ابری `typefixerAi` توکن Firebase، `email_verified` و App Check را بررسی می‌کند؛ قوانین Firestore فقط مالک را مجاز می‌داند.
- ورودی کاربر به خط فرمان/`cmd` داده نمی‌شود؛ URLها فقط `http/https` با `ShellExecute` باز می‌شوند؛ هیچ دسترسی ادمینی لازم نیست.
