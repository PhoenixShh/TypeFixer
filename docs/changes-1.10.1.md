# تغییرات نسخهٔ ۱.۱۰.۱: حذف OpenCode Go، حذف وضعیت تکراری بالای پنجره و اندازهٔ ثابت راهنما/درباره

نسخهٔ ۱٫۱۰٫۱ یک وصله است: پرووایدر داخلی OpenCode Go حذف شد، قرص وضعیت تکراری نوار عنوان پنجرهٔ اصلی حذف شد و پنجره‌های راهنما/درباره دیگر پس از باز شدن خودکار بزرگ نمی‌شوند. سایر قابلیت‌ها، اندازهٔ پنجره‌ها و ظاهر برنامه حفظ شده‌اند.

## ۱. حذف OpenCode Go

- preset `opencode-go` از `AiProviders.All` حذف شد؛ کلید ترجمهٔ `AiProviderOpenCodeGo` از `strings.fa.json`/`strings.en.json` پاک شد و کد مخصوص هدر `x-opencode-session` از `AiService` حذف شد.
- در شروع برنامه کلید قدیمی `ai-key-opencode-go.bin` (کنار `ai-key-mistral.bin`) پاک می‌شود. اگر `AiProvider` ذخیره‌شده `opencode-go` باشد، `SettingsStore.Normalize` آن را به Firebase/Gemini برمی‌گرداند و مدل `kimi-k3` را با مدل پیش‌فرض پرووایدر جایگزین می‌کند.
- فهرست پرووایدرهای داخلی اکنون: Gemini (کلید شخصی)، Firebase (حساب Google، در بیلد configured)، OpenAI، Groq، DeepSeek، OpenRouter، xAI و Ollama محلی. پرووایدر کاستوم OpenAI-compatible دست‌نخورده است.
- ایندکس‌های UIA و راهنمای پرتابل به‌روز شدند (Ollama از ۸ به ۷ در بیلد configured).

## ۲. حذف وضعیت تکراری بالای پنجرهٔ اصلی

- قرص وضعیت مرکزی `TitleBar` (`StatusLabel`/`StatusDot`، `ShowStatus`، `SetStatus`) حذف شد؛ `MainWindow` دیگر `ShowStatus="True"` ندارد و `UpdateStatusLine` فقط نوار وضعیت پایین `StatusText` را به‌روز می‌کند.
- `StatusBar` پایین (live region)، `TrayToast` برای اعلان‌های بیرون پنجره و وضعیت فعال/غیرفعال با متن `StatusEnabled`/`StatusDisabledApp` در نوار پایین حفظ شدند. اندازه و چیدمان پنجرهٔ اصلی تغییر نکرد.

## ۳. اندازهٔ ثابت پنجره‌های راهنما و درباره

- `InfoWindow` دیگر `EnableContentAutoFit()` و `EnableWindowMemory(InfoKey)` را صدا نمی‌زند؛ علت پرش، اندازه‌گیری کامل `FlowDocumentScrollViewer` در auto-fit و بزرگ‌کردن پنجره بعد از اولین رندر بود.
- راهنما و درباره همیشه با ۷۲۰×۵۸۰ (XAML) باز می‌شوند و محتوای بلند در همان پنجره اسکرول می‌شود؛ `InfoKey` از `WindowMemory` هم حذف شد تا اندازهٔ بزرگ ذخیره‌شدهٔ نسخه‌های قبل بازیابی نشود. پنجره همچنان قابل تغییر اندازهٔ دستی است.

## ۴. نسخه، آزمون و بسته

- نسخه به `1.10.1` / `1.10.1.0` در `TypeFlow.App.csproj`، `TypeFlow.Core.csproj`، `assets/app.manifest`، `packaging/build.ps1` و `packaging/inno/TypeFixer.iss` ارتقا یافت.
- `dotnet build TypeFlow.slnx -c Release --no-incremental` → ۰ هشدار/۰ خطا؛ `dotnet test` → **۱۵۷ PASS / ۰ FAIL** (حذف آزمون OpenCode Go و افزودن بررسی مهاجرت `opencode-go` در آزمون موجود). آزمون نبود OpenCode Go در کاتالوگ/ترجمه و عدم وجود هدر session سبز است.
- آزمون UIA توسعه‌یافته (اسکریپت محلی؛ شواهد در [`evidence/1.10.1/uia-custom.txt`](evidence/1.10.1/uia-custom.txt)) روی بیلد توسعه → **۲۲ PASS / ۰ FAIL**: حذف OpenCode Go از کمبو، نبود `StatusLabel` بالا، به‌روزرسانی وضعیت پایین، و باز شدن راهنما/درباره با ۷۲۰×۵۸۰ در لحظهٔ باز شدن و پس از ۱٫۱ ثانیه بدون رشد.
- بسته‌های نهایی ۱.۱۰.۱ (آرشیو نسخه‌های قدیمی‌تر بخشی از نسخهٔ عمومی نیست):

| بسته | اندازه (بایت) | SHA-256 |
|---|---:|---|
| `dist/installer/TypeFixer-1.10.1-win64-setup.exe` | ۱۵۹٬۰۳۱٬۱۵۶ | `98332843140b540b8781c04c2d0f85971280816dd02c0cce01a38f19e544020e` |
| `dist/portable/TypeFixer-1.10.1-win64-portable.zip` | ۱۶۳٬۵۷۰٬۱۳۴ | `f20d46eba64e1afdc3942bf3af96e8c74db95b1b4401552be89cabe9c1d26f00` |
| `TypeFixer.exe` داخل پرتابل | ۱۹۴٬۵۸۲٬۹۵۳ | `655f6e3e323cafc4e490fd990049aadfc8e86aae746b4798968f02694fed1551` |
| `dist/update.json` | ۵۶۲ | `b545b5452da195263fec23bb672113ee75b36113d00bc99ebaf918d3cd6b5776` |
| `dist/update.json.sig` | ۶۸۴ | `4ea66bb9e55113d8cf68298aef474c5457946a1bb03f1af8786aa3ce7d3cb288` |

`FileVersion=1.10.1.0`، `ProductVersion=1.10.1`؛ بسته‌ها بدون Authenticode و مانیفست امضا‌شده و `VALID` هستند.

## ۵. محدودیت‌ها

- کلید واقعی پرووایدرهای ابری و ورود Google همچنان روی این ماشین آزمون نشده‌اند.
- پرووایدر کاستوم فقط OpenAI-compatible با Bearer است؛ OpenCode Go از فهرست داخلی حذف شده و هدر مخصوص آن دیگر ارسال نمی‌شود.
