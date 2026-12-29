# بررسی و به‌روزرسانی امن از GitHub Releases

TypeFixer قابلیت بررسی دستی (و اختیاری هنگام شروع) نسخهٔ جدید از GitHub Releases را ارائه می‌دهد. این قابلیت **بدون نیاز به امضای Authenticode** نیز امن است، چون مانیفست به‌روزرسانی با کلید RSA پین‌شدهٔ داخل برنامه امضا می‌شود و بسته پیش از اجرا با SHA-256 همان مانیفست تطبیق داده می‌شود.

## ۱. مدل اعتماد

1. یک جفت‌کلید **RSA-4096** برای پروژه ساخته شده است:
   - کلید عمومی در `TypeFlow.Core.UpdateTrust.PublicKeyBase64` داخل برنامه پین شده و نسخهٔ متنی آن در `packaging/update-public-key.txt` است.
   - کلید خصوصی فقط در `packaging/signing.local.update-key.txt` (git-ignored) است و باید به‌عنوان Secret با نام **`UPDATE_SIGNING_KEY`** در GitHub ذخیره شود. این فایل هرگز نباید کامیت، چاپ یا در لاگ نوشته شود.
2. هنگام انتشار، GitHub Actions فایل `update.json` را با RSA-PSS/SHA-256 امضا و `update.json.sig` (base64) را کنار آن منتشر می‌کند.
3. برنامه در زمان بررسی:
   - `update.json` و `update.json.sig` را از `https://github.com/<owner>/<repo>/releases/latest/download/` می‌گیرد؛
   - امضای مانیفست را با کلید پین‌شده بررسی می‌کند (اگر نامعتبر باشد، پیش از هر پردازشی رد می‌شود)؛
   - نسخه، تگ، لینک انتشار و ساختار بسته‌ها را اعتبارسنجی می‌کند؛
   - فقط HTTPS، میزبان‌های GitHub (`github.com` و میزبان‌های CDN رسمی انتشار)، بدون اطلاعات کاربری در URL، فقط پورت ۴۴۳ و حداکثر ۳ ریدایرکت با بازبینی میزبان؛
   - بسته را فقط از `https://github.com/<repo>/releases/download/<tag>/<name>` می‌گیرد، هم‌زمان SHA-256 را محاسبه می‌کند و در صورت عدم تطابق فایل را حذف می‌کند.

### چرا این روش برای بستهٔ بدون Authenticode امن است؟

امضای مانیفست مستقل از TLS و مخزن GitHub است؛ حتی اگر کسی فایل Release را عوض کند، بدون کلید خصوصی پروژه نمی‌تواند `update.json.sig` معتبر بسازد. SHA-256 داخل مانیفست امضاشده نیز مانع جایگزینی بسته می‌شود. بنابراین می‌توان بستهٔ بدون امضای Authenticode را با **هشدار واضح و تأیید صریح کاربر** اجرا کرد. در صورت وجود Authenticode معتبر، ناشر نمایش داده می‌شود؛ امضای مخدوش (bad digest) مسدود می‌شود.

## ۲. مخزن ثابت و رابط

- **مخزن به‌روزرسانی در زمان ساخت ثابت می‌شود** و در تنظیمات یا پنجرهٔ به‌روزرسانی قابل مشاهده/ویرایش نیست. مقدار پیش‌فرض `PhoenixShh/TypeFixer` است و هنگام ساخت با `-UpdateRepository owner/repo` یا متغیر `GITHUB_REPOSITORY` (در Actions) یا `TYPEFIXER_UPDATE_REPO` قابل تغییر است.
- مقدار در `AssemblyMetadata("UpdateRepository")` اسمبلی `TypeFlow.Core` قرار می‌گیرد و `UpdateConfig.Repository` آن را می‌خواند؛ اگر مقدار نامعتبر باشد، بررسی به‌روزرسانی با پیام خطا غیرفعال می‌ماند.
- مقدار قدیمی `UpdateRepository` در `settings.json` کاربران نسخه‌های قبل نادیده گرفته می‌شود.
- در **تنظیمات ← داده و به‌روزرسانی** فقط این‌ها باقی مانده‌اند:
  - «بررسی خودکار به‌روزرسانی هنگام شروع برنامه» (پیش‌فرض خاموش): فقط مانیفست خوانده می‌شود و در صورت وجود نسخهٔ جدید یک اعلان سینی نمایش داده می‌شود؛ هیچ دانلود یا نصبی خودکار نیست.
  - «زبان پیش‌فرض OCR» (مرتبط با OCR).
  - «استفاده از Windows OCR در کنار Tesseract» (موتور دوم محلی؛ مرتبط با OCR).
  - راهنمای ابزارها.
- پنجرهٔ «بررسی به‌روزرسانی» از دکمهٔ صفحهٔ اصلی یا منوی سینی باز می‌شود:
  - نمایش نسخهٔ فعلی و یادآوری کانال رسمی انتشار (بدون نمایش/ویرایش مخزن)؛
  - دکمهٔ «بررسی به‌روزرسانی»؛
  - نمایش نسخهٔ جدید، تاریخ انتشار و یادداشت انتشار؛
  - انتخاب بستهٔ نصبی (Setup) یا پرتابل (ZIP)؛
  - دانلود با نوار پیشرفت، بررسی SHA-256 و نمایش وضعیت Authenticode (معتبر / بدون امضا / untrusted / مخدوش)؛
  - «اجرای نصاب» فقط پس از تأیید و فقط برای Setup؛ برای بستهٔ پرتابل فقط «نمایش فایل»/باز کردن صفحهٔ انتشار.
- اگر بسته امضای Authenticode معتبر نداشته باشد، پنجرهٔ تأیید با متن هشدار نمایش داده می‌شود و اجرا فقط با انتخاب «بله» انجام می‌شود.
- پیش از اجرای نصاب، SHA-256 و Authenticode فایل دانلودشده دوباره بررسی می‌شوند تا فایل بین دانلود و اجرا دست‌کاری نشود.

## ۳. قالب `update.json`

```json
{
  "schema": 1,
  "version": "1.11.0",
  "tag": "v1.11.0",
  "publishedAt": "2026-12-30T12:00:00Z",
  "releaseUrl": "https://github.com/PhoenixShh/TypeFixer/releases/tag/v1.11.0",
  "notes": "یادداشت انتشار (اختیاری)",
  "installer": { "name": "TypeFixer-1.11.0-win64-setup.exe", "sha256": "…", "size": 0 },
  "portable": { "name": "TypeFixer-1.11.0-win64-portable.zip", "sha256": "…", "size": 0 }
}
```

- `schema` فعلاً فقط `1` است.
- `version` باید `x.y.z` و `tag` دقیقاً `v` + همان نسخه باشد.
- نام بسته‌ها باید با الگوی امن `[A-Za-z0-9][A-Za-z0-9._-]{0,127}` سازگار و به‌ترتیب `.exe` و `.zip` باشند؛ `..` و مسیرها رد می‌شوند.
- اندازه هر بسته بین ۱ بایت و ۲۵۰ مگابایت است.
- `releaseUrl` باید `https://github.com/<همان مخزن>/releases/tag/v<version>` باشد.
- `update.json` با RSA-PSS/SHA-256 امضا و در `update.json.sig` به‌صورت base64 ذخیره می‌شود.

## ۴. ابزارها و اسکریپت‌ها

- `packaging/UpdateSigner/` — ابزار خط فرمان .NET 10:
  - `keygen --private <file> --public <file>`
  - `sign [--key <file>] --manifest <json> --sig <file>` (یا متغیر محیطی `TYPEFIXER_UPDATE_SIGN_KEY`)
  - `verify --public <file> --manifest <json> --sig <file>`
  - `manifest --version x.y.z --repo owner/repo --installer <exe> --portable <zip> [--notes <text>] --out <json>`
- `packaging/update-keygen.ps1` — تولید جفت‌کلید با مسیرهای پیش‌فرض git-ignored؛ برای جایگزینی کلید فعلی نیاز به `-Force` است.
- `packaging/sign-update.ps1` — امضا/تأیید مانیفست (پوشش‌دهندهٔ Secret در GitHub Actions).
- `packaging/build.ps1` — پس از ساخت Setup، `update.json` را می‌سازد؛ مقدار `-UpdateRepository` را هم به publish (برای متادیتای اسمبلی) و هم به تولید مانیفست می‌دهد. اگر کلید موجود باشد (فایل محلی یا `TYPEFIXER_UPDATE_SIGN_KEY`) آن را امضا و تأیید می‌کند. `-RequireUpdateSignature` نبود کلید را خطا می‌داند. ترتیب انتخاب مخزن: پارامتر `-UpdateRepository`، سپس `GITHUB_REPOSITORY`، سپس `TYPEFIXER_UPDATE_REPO`، سپس `PhoenixShh/TypeFixer`. با `-ReleaseNotesFile docs/release-notes.md` متن یادداشت‌ها در `notes` مانیفست قرار می‌گیرد.
- خروجی‌های `dist/`: علاوه بر ZIP و Setup، فایل‌های `update.json`، `update.json.sig`، `SHA256SUMS.txt` و `SIGNING.txt`.

## ۵. انتشار در GitHub

1. مخزن GitHub با نام `PhoenixShh/TypeFixer` (یا نامی که با `-UpdateRepository` می‌سازید) بسازید و Secretها را تنظیم کنید:
   - **`UPDATE_SIGNING_KEY`** (الزامی): محتوای فایل `packaging/signing.local.update-key.txt` (base64 کلید خصوصی PKCS#8). این کلید در زمان پیاده‌سازی تولید شد؛ آن را در جای امن نگه دارید.
   - `SIGN_PFX_BASE64` و `SIGN_PFX_PASSWORD` (اختیاری): اگر می‌خواهید Authenticode هم امضا شود (طبق `docs/signing.md`). در نبود این دو، workflow بسته‌های بدون Authenticode می‌سازد و در `SIGNING.txt` ثبت می‌کند.
   - متغیر اختیاری `TYPEFIXER_SIGN_TIMESTAMP_URL` برای سرور timestamp.
   - متغیر `RELEASE_AUTOMATION_ENABLED=true` فقط وقتی می‌خواهید push تگ `v*` به‌طور خودکار Release بسازد. تا وقتی این متغیر تنظیم نشده، اجرای خودکار تگ نادیده گرفته می‌شود و Release را می‌توان دستی با `workflow_dispatch` یا `gh release create` ساخت (تا تگ بدون Secret شکست‌خورده نسازد).
2. کد را push کنید و تگ `v1.11.0` را بزنید (یا workflow_dispatch را اجرا کنید، یا Release را دستی بسازید). workflow `.github/workflows/release.yml` (وقتی فعال باشد):
   - تست‌ها و ساخت را اجرا می‌کند و متن `docs/release-notes.md` را با `-ReleaseNotesFile` داخل `notes` مانیفست می‌گذارد؛
   - در صورت وجود Secretهای Authenticode، امضا می‌کند؛ در غیر این صورت `-SignMode none`؛
   - مانیفست را با `UPDATE_SIGNING_KEY` امضا و بررسی می‌کند (بدون آن workflow fail می‌شود)؛
   - بسته‌ها، `update.json`، `update.json.sig`، `SHA256SUMS.txt` و `SIGNING.txt` را در GitHub Release منتشر می‌کند و متن یادداشت را روی Release هم می‌گذارد.
3. کاربران TypeFixer نیازی به واردکردن مخزن ندارند؛ برنامه مخزن ثابت‌شده در زمان ساخت را بررسی می‌کند.

## ۶. آزمون محلی

```powershell
# ساخت مانیفست و امضا/تأیید با کلید محلی (بدون تماس با GitHub)
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\sign-update.ps1 -Action verify `
  -Manifest dist\update.json -Signature dist\update.json.sig

# بررسی خروجی ساخت
Get-Content dist\SIGNING.txt
```

- آزمون‌های واحد `FeatureTests` با یک کلید RSA آزمایشی، امضای معتبر/مخدوش/کلید اشتباه، SemVer، URL/ریدایرکت‌های ناامن، SHA-256/اندازه و دانلود با handler ساختگی را پوشش می‌دهند و `UpdateConfig` (ثابت‌بودن مخزن و مقدار پیش‌فرض) آزمون شده است.
- **توجه:** اجرای واقعی خودکار `release.yml` روی tag تا زمان تنظیم Secretهای مخزن و فعال‌کردن `RELEASE_AUTOMATION_ENABLED` آزمون نشده است؛ `UPDATE_SIGNING_KEY` باید در GitHub تنظیم شود. بسته‌های ۱.۱۱.۰ با مانیفست امضاشده، یادداشت‌های انتشار دوزبانه در مانیفست و بدون Authenticode به‌صورت Release عمومی منتشر می‌شوند و به‌روزرسانی زندهٔ ۱.۱۰.۳ → ۱.۱۱.۰ آزمون می‌شود (`evidence/1.11.0/`).

## ۷. چرخش کلید و ملاحظات

- **گم‌شدن یا افشای کلید خصوصی:** هر کسی که کلید را داشته باشد می‌تواند مانیفست جعلی امضا کند. در صورت افشا، کلید را با `packaging/update-keygen.ps1 -Force` عوض کنید، کلید عمومی جدید را در نسخهٔ بعدی برنامه پین کنید (تغییر `UpdateTrust.PublicKeyBase64`) و Secret را به‌روزرسانی کنید.
- **مخزن خصوصی:** GitHub Releases برای مخزن خصوصی نیاز به توکن دارد؛ برنامه توکن ارسال نمی‌کند، پس قابلیت به‌روزرسانی برای مخزن عمومی طراحی شده است.
- **حریم خصوصی:** بررسی دستی یا خودکار فقط به `github.com` و میزبان‌های CDN انتشار متصل می‌شود؛ هیچ شناسهٔ کاربری، تلمتری یا توکنی ارسال نمی‌شود. بررسی خودکار پیش‌فرض خاموش است. در صورت فعال‌سازی اختیاری حساب Google/همگام‌سازی/AI، ارتباط با میزبان‌های Google Firebase و Gemini نیز برقرار می‌شود (کاملاً جدا از UpdateClient و فقط با اقدام کاربر؛ جزئیات در [`firebase.md`](firebase.md)).
- **محدودیت نرخ GitHub:** چون از API گیت‌هاب استفاده نمی‌شود و فایل‌ها از مسیر `releases/latest/download` و CDN گرفته می‌شوند، محدودیت ۶۰ درخواست/ساعت API اعمال نمی‌شود.
- **بستهٔ پرتابل:** به‌روزرسانی خودکار فایل در حال اجرا انجام نمی‌شود؛ کاربر ZIP جدید را دانلود و در پوشهٔ دلخواه استخراج می‌کند.
- **امضای Authenticode:** بسته‌های محلی فعلی `dist/` بدون Authenticode هستند. امضای مانیفست این را جبران می‌کند اما هویت ناشر را برای SmartScreen/ویندوز اثبات نمی‌کند؛ برای trusted شدن به گواهی واقعی نیاز است (`docs/signing.md`).
