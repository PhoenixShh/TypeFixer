# تغییرات نسخهٔ ۱.۱۰.۲: تکمیل به‌روزرسانی از GitHub و انتشار عمومی

نسخهٔ ۱.۱۰.۲ یک وصلهٔ به‌روزرسانی برای TypeFixer است: مخزن رسمی به `PhoenixShh/TypeFixer` منتقل شد، یادداشت‌های انتشار در مانیفست امضاشده قرار می‌گیرند و در پنجرهٔ به‌روزرسانی نمایش داده می‌شوند، اعلان بررسی خودکار با کلیک پنجرهٔ به‌روزرسانی را باز می‌کند و ورک‌فلو انتشار، یادداشت‌ها و ZIP کامل را هم منتشر می‌کند. قابلیت‌های محلی و ابری برنامه تغییر رفتاری ندارند.

## ۱. مخزن رسمی و تغذیهٔ به‌روزرسانی

- مقدار پیش‌فرض مخزن در `UpdateConfig.DefaultRepository`، `TypeFlow.Core.csproj`، `packaging/build.ps1`، README و مستندات به `PhoenixShh/TypeFixer` تغییر کرد.
- بسته‌های ۱.۱۰.۲ با `-UpdateRepository PhoenixShh/TypeFixer` ساخته شده‌اند و `update.json` به `https://github.com/PhoenixShh/TypeFixer/releases/tag/v1.10.2` اشاره می‌کند.
- بررسی به‌روزرسانی همچنان مانیفست `releases/latest/download/update.json` و امضای `update.json.sig` را با کلید RSA-PSS پین‌شده بررسی می‌کند و SHA-256 و اندازهٔ بسته را پیش از اجرا می‌سنجد.

## ۲. یادداشت انتشار و اعلان

- `packaging/build.ps1` گزینهٔ `-ReleaseNotesFile` گرفت؛ متن `docs/release-notes.md` در فیلد `notes` مانیفست امضاشده قرار می‌گیرد.
- پنجرهٔ به‌روزرسانی همان `notes` را در کادر «یادداشت انتشار» نشان می‌دهد (در نبود متن، پیام «یادداشتی ثبت نشده»).
- اعلان بررسی خودکار هنگام شروع (اختیاری، پیش‌فرض خاموش) با کلیک کاربر پنجرهٔ به‌روزرسانی را باز می‌کند؛ اعلان‌های عادی برنامه همچنان رفتار قبلی را دارند.

## ۳. ورک‌فلو انتشار خودکار

- `.github/workflows/release.yml` یادداشت‌ها را از `docs/release-notes.md` به build می‌دهد، Release را با همان متن می‌سازد/به‌روزرسانی می‌کند، `update.json` و `.sig` و `SHA256SUMS.txt` و `SIGNING.txt` را بارگذاری می‌کند و ZIP کامل `TypeFixer-<version>-complete.zip` را به‌عنوان دارایی Release می‌سازد.
- اجرای خودکار با tag همچنان پشت متغیر `RELEASE_AUTOMATION_ENABLED=true` است؛ `workflow_dispatch` دستی در دسترس است و Secretها هرگز در فایل‌های مخزن نیستند.

## ۴. نسخه، آزمون و بسته

- نسخه به `1.10.2` / `1.10.2.0` در `TypeFlow.App.csproj`، `TypeFlow.Core.csproj`، `assets/app.manifest`، `packaging/build.ps1` و `packaging/inno/TypeFixer.iss` ارتقا یافت.
- `dotnet build TypeFlow.slnx -c Release --no-incremental` → ۰ هشدار/۰ خطا؛ `dotnet test` → **۱۵۷ PASS / ۰ FAIL**. (آزمون موجود مخزن پیش‌فرض و سیاست URL به `PhoenixShh/TypeFixer` به‌روز شد.)
- آزمون زندهٔ به‌روزرسانی از بستهٔ ۱.۱۰.۱: دریافت مانیفست امضاشدهٔ ۱.۱۰.۲ از `releases/latest`, تأیید امضا، بررسی SHA-256 و دانلود بسته. شواهد در `docs/evidence/1.10.2/`.

| بسته | اندازه (بایت) | SHA-256 |
|---|---:|---|
| `dist/installer/TypeFixer-1.10.2-win64-setup.exe` | ۱۵۹٬۰۴۲٬۱۳۴ | `e8e4974bb114e074362ef4eb9bffe67baf86af803a8238c7d0c8333046767593` |
| `dist/portable/TypeFixer-1.10.2-win64-portable.zip` | ۱۶۳٬۵۷۰٬۲۳۳ | `4b98154990ac5815879c0521c22b7f1a4746a206ffa0363972ca9350b2915437` |
| `dist/update.json` | ۱٬۲۱۴ | `1039e26cd6b094d7a9c46cdde061199c734115b2241f088f5a0880f2812cb75b` |
| `dist/update.json.sig` | ۶۸۴ | `bfd7ba87b390dde74d3c7e37a0271e1ad2dd75af10af22a8435e6502f2f32519` |

## ۵. محدودیت‌ها

- بسته‌های ۱.۱۰.۲ بدون Authenticode هستند؛ مانیفست به‌روزرسانی امضا و تأیید می‌شود.
- کلیدهای واقعی سرویس‌های ابری و ورود Google همچنان روی این ماشین آزمون نشده‌اند؛ جزئیات در `docs/limitations.md`.
