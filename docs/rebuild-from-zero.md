# بازسازی TypeFixer 1.10.1 از صفر

این چک‌لیست برای یک عامل یا توسعه‌دهندهٔ تازه است تا پروژه را از همین درخت بازسازی، آزمون و بسته‌بندی کند. مرجع جزئیات هر بخش در ستون آخر آمده است.

## ۱. پیش‌نیازها

- ویندوز ۱۱ x64 (برنامه WPF و OCR به Windows OCR/WinRT وابسته است).
- .NET SDK 10.0.x (`dotnet --version`) و PowerShell 5.1.
- برای ساخت نصب‌کننده: Inno Setup 6 (پیش‌فرض `%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe`).
- اختیاری: Python 3.12 با Pillow برای بازتولید آیکون؛ Node.js 20 برای تابع ابری `firebase/functions`؛ حساب Firebase برای قابلیت‌های ابری.
- هیچ کلید یا فایل پیکربندی Firebase در مخزن نیست. برای بیلد بدون ابر همهٔ ابزارهای محلی کار می‌کنند.

## ۲. ساخت و آزمون پایه

```powershell
dotnet build TypeFlow.slnx -c Release --no-incremental
dotnet test tests/TypeFlow.Tests/TypeFlow.Tests.csproj -c Release --nologo
dotnet build packaging/UpdateSigner/UpdateSigner.csproj -c Release --nologo
```

- خروجی مورد انتظار نسخهٔ ۱.۱۰.۱: ۰ هشدار/۰ خطا و **۱۵۷ تست PASS**. شواهد اجرای نهایی: [`evidence/1.10.1/build-and-test.txt`](evidence/1.10.1/build-and-test.txt).
- خروجی برنامه: `src/TypeFlow.App/bin/Release/net10.0-windows10.0.19041.0/TypeFixer.exe`. این مسیر خروجی ساخت است و در Git نیست.
- برای اجرای مستقیم بدون نصب: همان exe را اجرا کنید یا با `--portable` و پوشهٔ دادهٔ آزمایشی اجرا کنید. ساختار داده و تنظیمات در [`architecture.md`](architecture.md) آمده است.

## ۳. پیکربندی Firebase و هوش مصنوعی (اختیاری)

1. `packaging/firebase.example.json` را به `packaging/firebase.local.json` کپی و مقادیر پروژهٔ خود را پر کنید؛ این فایل در `.gitignore` است و هرگز نباید commit یا داخل ZIP شود.
2. `firebase/.firebaserc.example` را در صورت نیاز به `.firebaserc` کپی کنید (آن هم ignore است).
3. قوانین Firestore، Hosting و تابع `typefixerAi` را طبق [`firebase.md`](firebase.md) دیپلوی کنید. `functionsDeployed` در بیلد فقط وقتی `true` باشد گزینهٔ تابع ابری را نشان می‌دهد.
4. بیلد configured:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\build.ps1 -SignMode none -FirebaseConfig C:\path\to\firebase.local.json
```

- جزئیات OAuth Desktop، App Check، پرووایدرهای AI و چرخش توکن در [`firebase.md`](firebase.md) است. کلیدها فقط در فایل‌های محلی/متغیر محیطی می‌مانند؛ کلید هر پرووایدر با DPAPI روی دستگاه ذخیره می‌شود.

## ۴. OCR

- موتور Tesseract و مدل‌های `tessdata_best` در `assets/` و بستهٔ برنامه قرار دارند؛ جزئیات پیش‌پردازش، زبان‌ها و بنچمارک در [`ocr.md`](ocr.md) است.
- آزمون سریع OCR روی تصویر نمونه:

```powershell
src\TypeFlow.App\bin\Release\net10.0-windows10.0.19041.0\TypeFixer.exe --ocr-test image.png --ocr-lang fa+en --ocr-auto --ocr-out result.txt --data data-dir
```

- آزمون `--self-test` در بستهٔ نهایی (خروجی در [`evidence/1.10.1/selftest.txt`](evidence/1.10.1/selftest.txt)): تبدیل، معکوس، حروف بزرگ/کوچک، میان‌بر F6، انتخاب، کلیپ‌بورد و درج متن را می‌سنجد.

## ۵. بسته‌بندی و امضا

```powershell
# بستهٔ پرتابل + نصب‌کننده + مانیفست (بدون امضای Authenticode)
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\build.ps1 -SignMode none

# با مانیفست امضاشده (کلید خصوصی در فایل محلی git-ignored)
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\build.ps1 -SignMode none -RequireUpdateSignature -UpdateSignKeyFile C:\path\to\update-key.txt
```

- خروجی‌ها: `dist/portable/TypeFixer-<version>-win64-portable.zip`، `dist/installer/TypeFixer-<version>-win64-setup.exe`، `dist/update.json`، `dist/update.json.sig`، `dist/SHA256SUMS.txt` و `dist/SIGNING.txt`.
- کلید عمومی مانیفست در `packaging/update-public-key.txt` است؛ کلید خصوصی هرگز در مخزن نیست. تولید/چرخش کلید و Authenticode در [`updates.md`](updates.md) و [`signing.md`](signing.md) توضیح داده شده است.
- بسته‌های نهایی ۱.۱۰.۱ و هش‌های آن‌ها در [`evidence/1.10.1/package-hashes.txt`](evidence/1.10.1/package-hashes.txt) و `dist/SHA256SUMS.txt` ثبت شده‌اند. بسته‌ها بدون Authenticode هستند و مانیفست با RSA-PSS امضا و تأیید می‌شود.

## ۶. آزمون‌های UI و نصب

- تست‌های واحد/طلایی در `tests/TypeFlow.Tests/` هستند و در هر تغییر باید سبز بمانند.
- اسکریپت‌های UIA و نصب/ارتقای نسخه‌های قبل در آرشیو کاری محلی (خارج از مخزن عمومی) نگه‌داری می‌شوند و به باینری‌های نصب نسخه‌های قدیمی وابسته‌اند؛ در مخزن عمومی نیستند. نتیجهٔ نهایی و شمارش PASSها در [`testing.md`](testing.md) و [`evidence/1.10.1/`](evidence/1.10.1/) ثبت شده است.
- برای بررسی دستی نسخهٔ نصب‌شده: نصب‌کننده را در مسیر دارای فاصله نصب کنید، پنجره‌های اصلی/حساب/AI/OCR را باز کنید، دادهٔ کاربر را پس از ارتقا و حذف بررسی کنید و متن OCR نمونه را بسنجید. مراحل و نتیجهٔ مورد انتظار در [`build-and-release.md`](build-and-release.md) بخش ۶ آمده است.

## ۷. انتشار GitHub

- مخزن عمومی: `PhoenixDev/TypeFixer`؛ شاخهٔ اصلی `main`.
- `dist/` در Git نیست؛ فایل‌های نصب/پرتابل/مانیفست در GitHub Releases با برچسب `v1.10.1` بارگذاری می‌شوند.
- ورک‌فلو `.github/workflows/release.yml` با tag فقط وقتی اجرا می‌شود که متغیر مخزن `RELEASE_AUTOMATION_ENABLED` برابر `true` باشد؛ `workflow_dispatch` دستی همیشه در دسترس است. پیش از فعال‌کردن خودکار، Secretهای `UPDATE_SIGNING_KEY` و در صورت امضای Authenticode، Secretهای `SIGN_PFX_BASE64`/`SIGN_PFX_PASSWORD` و متغیرهای Firebase را طبق [`signing.md`](signing.md) تنظیم کنید.
- هرگز فایل‌های `firebase.local.json`، `signing.local.*`، `.firebaserc`، کلید خصوصی یا دادهٔ کاربر را در Issue/Release/مخزن قرار ندهید.

## ۸. قوانین تغییر نسخه

- نسخه را هم‌زمان در `src/TypeFlow.App/TypeFlow.App.csproj`، `src/TypeFlow.Core/TypeFlow.Core.csproj`، `assets/app.manifest`، `packaging/build.ps1`، `packaging/inno/TypeFixer.iss`، `docs/changes-<version>.md`، README و هش‌های بسته به‌روز کنید. جزئیات: [`build-and-release.md`](build-and-release.md) بخش ۷.
- تغییر در کد یا مستندات نباید بسته‌های `dist/` را بازسازی کند مگر آنکه نسخه/محصول عوض شود؛ هش‌های ثبت‌شده باید با فایل‌های واقعی بخوانند.
- `docs/re/` فقط شواهد پژوهشی مهندسی معکوس است و برای ساخت برنامه لازم نیست؛ باینری اصلی در مخزن نیست.

## ۹. نقشهٔ مستندات

- [`architecture.md`](architecture.md): هسته، اپ، داده، امنیت، Firebase/AI.
- [`ux-design.md`](ux-design.md): رابط، تم‌ها، موکاپ‌ها و پیش‌نمایش‌ها.
- [`firebase.md`](firebase.md): Firebase، AI Logic، پرووایدرها، App Check.
- [`ocr.md`](ocr.md): OCR محلی، بنچمارک و محدودیت‌ها.
- [`testing.md`](testing.md): آزمون‌ها، شواهد و تاریخچه.
- [`build-and-release.md`](build-and-release.md): ساخت، نصب‌کننده، خروجی‌ها.
- [`updates.md`](updates.md) و [`signing.md`](signing.md): به‌روزرسانی امن و انتشار.
- [`limitations.md`](limitations.md): محدودیت‌ها و ملاحظات امنیتی.
