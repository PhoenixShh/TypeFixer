<p align="center">
  <img src="assets/icon-256.png" alt="آیکون TypeFixer" width="108">
</p>

<h1 align="center">TypeFixer</h1>

<p align="center"><strong>اصلاح متن با چیدمان اشتباه صفحه‌کلید، استخراج متن با OCR محلی و تجربه‌ای سریع برای کارهای روزمرهٔ متن در ویندوز — به فارسی و انگلیسی.</strong></p>

<p align="center">
  <a href="https://phoenixshh.github.io/TypeFixer/"><img alt="وب‌سایت" src="https://img.shields.io/badge/website-GitHub%20Pages-2bb3a3?style=flat-square"></a>
  <a href="https://github.com/PhoenixShh/TypeFixer/releases/latest"><img alt="آخرین نسخه" src="https://img.shields.io/github/v/release/PhoenixShh/TypeFixer?style=flat-square"></a>
  <a href="https://github.com/PhoenixShh/TypeFixer/actions/workflows/ci.yml"><img alt="CI" src="https://img.shields.io/github/actions/workflow/status/PhoenixShh/TypeFixer/ci.yml?branch=main&amp;style=flat-square"></a>
  <a href="LICENSE"><img alt="مجوز MIT" src="https://img.shields.io/github/license/PhoenixShh/TypeFixer?style=flat-square"></a>
  <img alt="ویندوز ۱۰/۱۱ x64" src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20x64-0078D4?style=flat-square">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square">
  <a href="README.md"><img alt="English README" src="https://img.shields.io/badge/README-English-0f766e?style=flat-square"></a>
</p>

<p align="center">
  <a href="https://phoenixshh.github.io/TypeFixer/"><img src="assets/social-preview.png" alt="TypeFixer — جعبه‌ابزار متن فارسی و انگلیسی برای ویندوز" width="100%"></a>
</p>

TypeFixer یک ابزار دوزبانهٔ **فارسی/انگلیسی** برای **ویندوز ۱۰/۱۱ x64** است که با **‎.NET 10 و WPF** ساخته شده. برنامه در سینی سیستم زندگی می‌کند، به‌صورت پیش‌فرض آفلاین کار می‌کند و همان دردهای کوچک متن را حل می‌کند: چیدمان اشتباه صفحه‌کلید، متن معکوس، رفت‌وبرگشت کپی/OCR، کد QR، متن‌های پرتکرار و پشتیبان‌گیری. همگام‌سازی ابری و هوش مصنوعی اختیاری‌اند و بدون اقدام صریح شما اجرا نمی‌شوند.

**آخرین نسخه:** `1.11.0` · **وب‌سایت:** [phoenixshh.github.io/TypeFixer](https://phoenixshh.github.io/TypeFixer/) · **نویسنده:** [PhoenixDev](https://github.com/PhoenixShh)

## ✨ قابلیت‌ها

| | |
|---|---|
| **⌨️ چیدمان و متن** | `F10` چیدمان فارسی ↔ انگلیسی و زبان‌های دوم دیگر را اصلاح می‌کند؛ `F6` متن را معکوس می‌کند؛ `Shift+F10` بزرگی حروف را تغییر می‌دهد؛ کلیپ‌بورد پس از هر عملیات بازگردانده می‌شود. |
| **🔍 OCR محلی** | Tesseract 5.2 با ۹ مدل زبانی و Windows OCR در صورت نصب، تشخیص خودکار زبان، پیش‌پردازش برای پنل‌های تیره و تصاویر کم‌کنتراست و میان‌بر انتخاب ناحیهٔ صفحه (`Ctrl+Alt+O`). |
| **🧰 فضای کار** | فضای کار متنی با شمارندهٔ زنده، ساخت QR، متن‌های پرتکرار، جستجو/ترجمهٔ وب، خواندن با صدای ویندوز، نوار نشانگرها و نشانگر زبان کنار نشانگر ماوس. |
| **🗂 فایل و پشتیبان** | تبدیل دسته‌ای برای `.txt/.md/.srt/.vtt/.csv/.log` با حفظ زمان‌بندی زیرنویس؛ پشتیبان رمزگذاری‌شدهٔ `.tfbak` (رمز عبور یا DPAPI). |
| **🖥 پس‌زمینه و سینی** | اجرای خودکار اختیاری ویندوز فقط در سینی انجام می‌شود؛ اجرای دوبارهٔ برنامه پنجرهٔ اصلی را جلو می‌آورد. اعلان‌های عملیات اختیاری‌اند (پیش‌فرض خاموش). |
| **☁️ همگام‌سازی اختیاری** | ورود با حساب Google (OAuth loopback + PKCE) و همگام‌سازی سرتاسری با Firebase Firestore (PBKDF2-SHA256 + AES-256-GCM). Firebase فقط دادهٔ رمزشده را می‌بیند. |
| **🤖 هوش مصنوعی اختیاری** | AI با حساب Google از طریق Firebase AI Logic، یا کلید شخصی برای Gemini، OpenAI، Groq، DeepSeek، OpenRouter، xAI، Ollama محلی یا سرویس OpenAI-compatible کاستوم. متن‌های بلند خودکار تکه‌تکه می‌شوند. |
| **🎨 دو تم، دو زبان** | «شب کهربایی» (تیره) و «کاغذ و مرکب» (روشن)؛ رابط کامل فارسی راست‌به‌چپ و انگلیسی چپ‌به‌راست؛ اندازهٔ فونت از ۸۵٪ تا ۱۳۰٪. |
| **🔄 به‌روزرسانی امن** | بررسی GitHub Releases همین مخزن؛ `update.json` با RSA-PSS امضا می‌شود و اندازه و SHA-256 هر بسته بررسی می‌شود. یادداشت انتشار در پنجرهٔ به‌روزرسانی نمایش داده می‌شود و اعلان اختیاری شروع برنامه با کلیک آن را باز می‌کند. |

## 📦 دانلود

آخرین نسخه را از **[GitHub Releases](https://github.com/PhoenixShh/TypeFixer/releases/latest)** دریافت کنید:

| بسته | توضیح |
|---|---|
| [`TypeFixer-1.11.0-win64-setup.exe`](https://github.com/PhoenixShh/TypeFixer/releases/latest/download/TypeFixer-1.11.0-win64-setup.exe) | نصب‌کنندهٔ تک‌کاربره (Inno Setup)، بدون نیاز به دسترسی ادمین |
| [`TypeFixer-1.11.0-win64-portable.zip`](https://github.com/PhoenixShh/TypeFixer/releases/latest/download/TypeFixer-1.11.0-win64-portable.zip) | نسخهٔ پرتابل تک‌فایل؛ داده‌ها در پوشهٔ `data` کنار فایل اجرایی می‌مانند |
| `update.json` · `update.json.sig` · `SHA256SUMS.txt` · `SIGNING.txt` | مانیفست امضاشده، هش‌ها و وضعیت امضا |

**پیش‌نیاز:** ویندوز ۱۰ (بیلد ۱۹۰۴۱ یا جدیدتر) یا ویندوز ۱۱، x64. نسخهٔ پرتابل self-contained است. برای قابلیت‌های محلی به هیچ حسابی نیاز نیست.

**یکپارچگی:** بسته‌ها فعلاً **امضای Authenticode ندارند**، بنابراین SmartScreen ممکن است در اولین اجرا هشدار دهد. مانیفست به‌روزرسانی امضا و تأیید می‌شود؛ فایل‌های دانلودشده را با `SHA256SUMS.txt` مقایسه کنید:

| فایل | SHA-256 |
|---|---|
| `TypeFixer-1.11.0-win64-setup.exe` | `2013f8b91acc4a18c183ad543e7ef073a4ff93a6467768477dc2ad250756bb0a` |
| `TypeFixer-1.11.0-win64-portable.zip` | `3fff730f63cdfa3029ddfee7e4e80f89fff71b6cc9a123793d6be97d77fe5fc5` |

## 🚀 شروع سریع

1. TypeFixer را نصب کنید یا ZIP پرتابل را استخراج کرده و `TypeFixer.exe` را اجرا کنید.
2. متنی را در هر برنامه‌ای انتخاب کنید و **`F10`** را برای اصلاح چیدمان، **`F6`** را برای معکوس‌سازی یا **`Shift+F10`** را برای تغییر بزرگی حروف بزنید.
3. **`Ctrl+Alt+O`** را بزنید و ناحیه‌ای از صفحه را انتخاب کنید تا پنجرهٔ OCR باز شود؛ روی **استخراج متن** کلیک کنید. تا وقتی خودتان اقدام AI نکنید، چیزی از رایانه خارج نمی‌شود.
4. از **تنظیمات** میان‌برها، تم، اندازهٔ فونت، زبان دوم یا بررسی اختیاری به‌روزرسانی هنگام شروع را تنظیم کنید.
5. قابلیت‌های اختیاری ابری و AI در بخش **حساب و همگام‌سازی** هستند و فقط پس از فعال‌سازی و کلیک شما داده ارسال می‌کنند.

**میان‌برهای پیش‌فرض:** `F10` چیدمان · `F6` معکوس · `Shift+F10` بزرگی حروف · `Ctrl+G` جستجو · `Ctrl+T` ترجمه · `Ctrl+M` کد QR · `Alt+C` ذخیرهٔ متن · `Alt+V` درج متن · `Ctrl+Q` خواندن با صدا · `Ctrl+Alt+O` OCR ناحیه‌ای.

## 🖼 تصاویر

| فضای کار اصلی | OCR محلی | دستیار هوش مصنوعی |
|---|---|---|
| ![پنجرهٔ اصلی](docs/site/fa/main.png) | ![پنجرهٔ OCR](docs/site/fa/ocr.png) | ![دستیار AI](docs/site/fa/ai.png) |
| **حساب و همگام‌سازی** | **تنظیمات** | **تبدیل دسته‌ای** |
| ![حساب و همگام‌سازی](docs/site/fa/cloud.png) | ![تنظیمات](docs/site/fa/settings.png) | ![تبدیل دسته‌ای](docs/site/fa/batch.png) |

صفحهٔ معرفی دوزبانه با سوییچ تعاملی زبان، کارت‌های دانلود و گالری در [GitHub Pages](https://phoenixshh.github.io/TypeFixer/) در دسترس است.

## 🔐 حریم خصوصی و امنیت

- **اول محلی:** تبدیل، OCR، خواندن با صدا، پشتیبان‌گیری و تبدیل دسته‌ای روی دستگاه شما اجرا می‌شوند. برنامه **هیچ تلمتری یا تحلیل آماری** ندارد.
- **بدون ارسال پس‌زمینه:** ارتباط شبکه‌ای فقط وقتی رخ می‌دهد که جستجو/ترجمه را باز کنید، به‌روزرسانی را بررسی کنید یا صریحاً قابلیت‌های ابری/AI را فعال کنید.
- **کلیدها پیش شما می‌مانند:** کلید شخصی هر پرووایدر جداگانه با DPAPI ویندوز (`ai-key-<id>.bin`) ذخیره می‌شود و به پرووایدر دیگری فرستاده نمی‌شود.
- **همگام‌سازی رمزگذاری‌شده:** عبارت عبور از دستگاه خارج نمی‌شود؛ Firebase فقط دادهٔ رمزشده و متادیتای کمینه را می‌بیند.
- **به‌روزرسانی تأییدشده:** مانیفست با کلید RSA-PSS پین‌شده بررسی می‌شود و اندازه و SHA-256 بسته پیش از پیشنهاد نصب سنجیده می‌شود.
- **سخت‌سازی Firebase:** تابع ابری App Check را اجباری بررسی می‌کند، برنامه هدر `X-Firebase-AppCheck` را می‌فرستد و قوانین Firestore فقط به مالک اجازهٔ خواندن/نوشتن اسناد همگام‌سازی رمزشده را می‌دهد؛ اسناد سهمیه فقط سمت سرور قابل نوشتن‌اند.

برای گزارش خصوصی آسیب‌پذیری از **GitHub Security Advisories** استفاده کنید — [`SECURITY.md`](SECURITY.md). هرگز کلید، توکن یا متن شخصی را در Issue عمومی قرار ندهید. جزئیات بیشتر: [سیاست حریم خصوصی](https://phoenixshh.github.io/TypeFixer/privacy.html) · [`docs/firebase.md`](docs/firebase.md) · [`docs/limitations.md`](docs/limitations.md).

## 📚 مستندات

- **وب‌سایت:** [phoenixshh.github.io/TypeFixer](https://phoenixshh.github.io/TypeFixer/)
- **راهنمای انگلیسی:** [`README.md`](README.md)
- **معماری:** [`docs/architecture.md`](docs/architecture.md)
- **OCR:** [`docs/ocr.md`](docs/ocr.md)
- **راه‌اندازی و امنیت Firebase / AI:** [`docs/firebase.md`](docs/firebase.md)
- **به‌روزرسانی و امضا:** [`docs/updates.md`](docs/updates.md) · [`docs/signing.md`](docs/signing.md)
- **آزمون و شواهد:** [`docs/testing.md`](docs/testing.md) · [`docs/evidence/1.11.0/`](docs/evidence/1.11.0/)
- **محدودیت‌ها:** [`docs/limitations.md`](docs/limitations.md)
- **فهرست کامل مستندات:** [`docs/README.md`](docs/README.md)

## 📄 مجوز

کد اصلی TypeFixer تحت **مجوز MIT** منتشر می‌شود — [`LICENSE`](LICENSE). اجزای شخص ثالث مجوز خودشان را دارند: فونت‌های Vazirmatn و Lalezar (SIL OFL)، Tesseract و مدل‌های `tessdata_best` (Apache-2.0)، Leptonica (BSD-2-Clause) و رانتایم VC++. جزئیات در [`THIRD-PARTY-NOTICES.txt`](THIRD-PARTY-NOTICES.txt).

---

<p align="center"><sub>ساخته و نگه‌داری‌شده توسط <a href="https://github.com/PhoenixShh">PhoenixDev</a> · TypeFixer — ابزار متن فارسی/انگلیسی برای ویندوز.</sub></p>
