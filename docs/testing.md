# آزمون و تأیید TypeFixer 1.11.0

این سند شواهد آزمون‌های اجراشده روی بیلد نهایی را ثبت می‌کند. شواهد نسخهٔ جاری در [`evidence/1.11.0/`](evidence/1.11.0/) است؛ شواهد نسخه‌های ۱.۱۰.۳، ۱.۱۰.۲ و ۱.۱۰.۱ در پوشه‌های متناظر `evidence/` نگه داشته شده‌اند. همهٔ آزمون‌ها روی ویندوز ۱۱ x64، .NET SDK 10.0.405، PowerShell 5.1 و Node.js 24 اجرا شدند.

## ۱. ساخت، آزمون واحد و بسته‌بندی

**۱.۱۱.۰:** اجرای خودکار پس‌زمینه در ویندوز، چیدمان فشردهٔ صفحهٔ اصلی (ابزارهای بیشتر زیر جستجو/ترجمه، پنجرهٔ ۱۱۲۰×۷۲۰)، تنظیم اختیاری اعلان‌های دسکتاپ (پیش‌فرض خاموش)، ارائه‌دهندهٔ مشترک App Check و ارسال هدر در Auth/Firestore، بازطراحی سایت GitHub Pages، پاک‌سازی کامل آثار قدیمی و سخت‌سازی امنیتی.

```powershell
dotnet build TypeFlow.slnx -c Release --nologo
dotnet test tests/TypeFlow.Tests/TypeFlow.Tests.csproj -c Release --no-build --nologo
node --check firebase/functions/index.js
node --test firebase/functions/appcheck.test.js
```

- `dotnet build` → **۰ هشدار / ۰ خطا**.
- `dotnet test` → **۱۶۱ PASS / ۰ FAIL / ۰ Skip** ([`evidence/1.11.0/build-and-test.txt`](evidence/1.11.0/build-and-test.txt)).
- اسکن امنیتی Mimosa: ۰ یافته در deep/normal؛ ۲۴۵ بسته، ۰ advisory (جزئیات و محدودیت coverage در [`evidence/1.11.0/mimosa-security-scan.txt`](evidence/1.11.0/mimosa-security-scan.txt) و بخش ۴).
- تست‌های تازه در `ReleaseHardeningTests`: ساخت/تفسیر Run value و `--startup`، تبادل و کش توکن App Check، ارسال هدر App Check در Firestore، ارسال `requestUri` دقیق و retry یک‌باره در ورود Google.
- `node --check` و ۵ تست Node → **۵ PASS**.
- بسته‌بندی با `packaging/build.ps1 -SignMode none -RequireUpdateSignature -RequireFirebase -ReleaseNotesFile docs/release-notes.md -FirebaseConfig <private>/firebase.local.json` → موفق؛ `UPDATE_MANIFEST_SIGNATURE=VALID`؛ هش‌ها و اندازه‌ها در [`evidence/1.11.0/package-hashes.txt`](evidence/1.11.0/package-hashes.txt).
- `-RequireFirebase` باعث می‌شود build در صورت نبود حداقل `projectId`/`apiKey`/`googleClientId` متوقف شود. بیلد ۱.۱۱.۰ با پیکربندی واقعی ساخته شد و در پنجرهٔ حساب، ورود Google و پرووایدر «Google Gemini (حساب Google)» فعال است.

## ۲. آزمون اجرای پس‌زمینه

[`evidence/1.11.0/startup.txt`](evidence/1.11.0/startup.txt):

- اجرای exe بستهٔ پرتابل با `--startup --data <temp>`: فرایند زنده ماند و **هیچ پنجرهٔ قابل‌مشاهده‌ای** نداشت (`startup_visible_windows=0`).
- اجرای دستی دوم بدون `--startup`: نمونهٔ دوم خارج شد و نمونهٔ اول پنجرهٔ اصلی را نمایش داد (`after_second_visible_windows=2`، عنوان شامل `TypeFixer`).
- نتیجه: `STARTUP_TEST_PASS`.

## ۳. رابط و سایت

- رندر WPF با `TYPEFLOW_RENDER_VISUAL=1` در حالت‌های EN/FA و تم روشن/تیره: صفحهٔ اصلی ۱۱۲۰×۷۲۰ بدون بریدگی؛ هر شش ابزار زیر جستجو/ترجمه قابل مشاهده‌اند.
- اسکرین‌شات‌های سایت از بیلد جاری به‌روزرسانی شدند: Hero روشنِ `docs/site/hero-paper-en.png`/`hero-paper-fa.png` و گالری EN/FA در `docs/site/en/` و `docs/site/fa/`؛ `README.md` و `README.fa.md` هم تصاویر هم‌زبان خود را نشان می‌دهند.
- سایت با Chrome headless در ۱۴۴۰px (EN و FA)، ۵۰۰px (موبایل) و صفحهٔ Privacy بررسی شد؛ بدون سرریز افقی، با RTL صحیح و سوییچ زبان (`?lang=fa` و localStorage).
- CSP متای سایت فقط منابع محلی را مجاز می‌کند (`default-src 'self'`، بدون اتصال خارجی).

## ۴. امنیت و وابستگی‌ها

- `dotnet list TypeFlow.slnx package --vulnerable --include-transitive` → هیچ بستهٔ آسیب‌پذیری در سه پروژه یافت نشد.
- `npm audit --omit=dev` در `firebase/functions` پس از افزودن `package-lock.json` و override نسخهٔ `uuid` → **۰ آسیب‌پذیری**.
- **اسکن امنیتی Mimosa:** اسکن کامل مخزن در عمق `deep` (دو بار، یکی با focusFiles و یکی کامل) و `normal` اجرا شد؛ جزئیات scanId/seal/coverage در [`evidence/1.11.0/mimosa-security-scan.txt`](evidence/1.11.0/mimosa-security-scan.txt). هر چهار اسکن **۰ یافته** و **۲۴۵ بسته / ۰ advisory** داشتند. اسکن deep با job status `completed` و seal معتبر تمام شد اما Mimosa coverage آن را به‌دلیل محدودیت تحلیل گراف فراخوانی (dynamic dispatch/scale) `partial/inconclusive` علامت می‌زند؛ اسکن `normal` با پوشش کامل (`completeness=complete`، `gaps=[]`) تکمیل شد. هیچ یافته‌ای برای رفع وجود نداشت و artifacts خام بیرون از مخزن نگه داشته می‌شوند.
- ورک‌فلوهای CI و Release: Actionها به commit SHA پین شدند، `persist-credentials: false`، مجوزهای حداقلی، `-RequireFirebase` در Release.
- بررسی فایل‌های ردیابی‌شده: بدون کلید/توکن/PFX؛ `.gh-token*` در `.gitignore`.
- تابع ابری روی پروژهٔ واقعی Firebase دیپلوی/آزمون نشده است؛ استقرار و آزمون زنده نیازمند Blaze و Firebase CLI است.

## ۵. ورود Google و همگام‌سازی

- پیکربندی بیلد ۱.۱۱.۰ شامل `projectId`، `apiKey`، `googleClientId`، `googleClientSecret`، `appCheckAppId` و `appCheckDebugToken` است (فقط booleanهای وجودی در خروجی build چاپ می‌شوند).
- تست‌های خودکار: هدر `X-Firebase-AppCheck` در `signInWithIdp` و Firestore، تبادل توکن با کش، retry یک‌باره پس از ۴۰۱ App Check، و `requestUri` برابر `redirect_uri`.
- **آزمون تعاملی واقعی:** ورود واقعی به حساب Google و همگام‌سازی بین دو پروفایل نیاز به تعامل کاربر در مرورگر دارد و در فاز انتشار/تأیید شما انجام و در `evidence/1.11.0/` ثبت می‌شود. در صورت خطای سمت کنسول (OAuth client، محدودیت API key یا App Check enforcement)، پیام دقیق‌تر در پنجرهٔ حساب نمایش داده می‌شود و راهنمای عیب‌یابی در [`firebase.md`](firebase.md) آمده است.

## ۶. شواهد نسخه‌های قبلی

- ۱.۱۰.۳: ۱۵۸ تست، ۵ تست Node، مانیفست VALID و آزمون زندهٔ ۱.۱۰.۲ → ۱.۱۰.۳ ([`evidence/1.10.3/`](evidence/1.10.3/)).
- ۱.۱۰.۲: تکمیل به‌روزرسانی GitHub و آزمون زندهٔ ۱.۱۰.۱ → ۱.۱۰.۲ ([`evidence/1.10.2/`](evidence/1.10.2/)).
- ۱.۱۰.۱: ساخت/تست، UIA، باتری رابط، self-test و هش‌های بسته ([`evidence/1.10.1/`](evidence/1.10.1/)).
- آزمون زندهٔ به‌روزرسانی ۱.۱۰.۳ → ۱.۱۱.۰ از GitHub Releases انجام شد: `manifest_version=1.11.0`، `update_available=True`، یادداشت‌های دوزبانه (۱۶۶۰ نویسه)، `sha256_match=True` و `LIVE_UPDATE_OK`؛ خروجی در [`evidence/1.11.0/live-update.txt`](evidence/1.11.0/live-update.txt). نصب‌کننده اجرا نشد.
