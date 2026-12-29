# امضای کد (Authenticode) و انتشار در GitHub

بسته‌های ۱.۱۱.۰ در `dist/` فعلاً **بدون امضای Authenticode** هستند (اما مانیفست به‌روزرسانی با کلید RSA پروژه امضا شده است — [`updates.md`](updates.md)). این سند خط لولهٔ امضا را توضیح می‌دهد که بدون نیاز به `signtool.exe`/Windows SDK (با `Set-AuthenticodeSignature`/`Get-AuthenticodeSignature` داخلی PowerShell 5.1) کار می‌کند و برای انتشار عمومی در GitHub آماده است.

> **مهم:** امضای self-signed فقط برای آزمایش خط لوله است و SmartScreen/ویندوز آن را trusted نمی‌داند. برای انتشار عمومی باید گواهی معتبر از CA، Azure Trusted Signing یا سرویس OSS مانند SignPath.io استفاده شود. تا آن زمان بسته‌های `dist/` بدون امضا باقی می‌مانند و نباید با امضای self-signed جایگزین شوند. امضای Authenticode **اختیاری** و امضای مانیفست به‌روزرسانی (`UPDATE_SIGNING_KEY`) **الزامی** است؛ بنابراین می‌توان بدون گواهی هم Release امن‌تری منتشر کرد.

## ۱. معماری امضا در ساخت

`packaging/build.ps1` در حالت امضا این ترتیب را اجرا می‌کند:

1. تست‌ها (`dotnet test`).
2. publish نسخهٔ پرتابل.
3. **امضای `TypeFixer.exe`** (قبل از ساخت ZIP؛ امضای Authenticode روی تک‌فایل self-contained اعمال می‌شود).
4. ساخت ZIP پرتابل.
5. کامپایل Inno Setup با `SignTool=typesign`؛ Inno Setup خودش **Setup.exe** و **uninstaller جاسازی‌شده** (`unins000.exe`) را امضا می‌کند (`SignedUninstaller=yes`).
6. تأیید امضای `TypeFixer.exe` و `Setup.exe` با `Get-AuthenticodeSignature`، تولید/امضای `update.json` (در صورت وجود کلید) و نوشتن `SHA256SUMS.txt` (شامل ZIP، Setup، `update.json` و `.sig`) و `SIGNING.txt`.

اگر امضا فعال نباشد، `SIGNING.txt` صریحاً `SIGNING_MODE=none` و `UNSIGNED BUILD` را ثبت می‌کند. ZIP قابل امضای Authenticode نیست؛ اعتبار آن با `SHA256SUMS.txt` و امضای `TypeFixer.exe` داخل آن بررسی می‌شود.

### فایل‌های مرتبط

- `packaging/sign.ps1`: امضا/تأیید/ساخت گواهی تست.
- `packaging/sign-inno.ps1`: wrapper مورد استفادهٔ Inno SignTool (فایل `$f` را امضا می‌کند).
- `packaging/build.ps1`: پارامترهای `-SignMode auto|none|pfx|store|self-signed`، `-RequireSignature`، `-OutputRoot`، `-TimestampUrl`، `-NoTimestamp`، `-UpdateRepository`، `-UpdateSignKeyFile`، `-RequireUpdateSignature`، `-ReleaseNotes`.
- `packaging/update-keygen.ps1`، `packaging/sign-update.ps1` و `packaging/UpdateSigner/`: تولید کلید RSA و امضا/تأیید مانیفست به‌روزرسانی.
- `packaging/inno/TypeFixer.iss`: بخش `#ifdef SignEnabled` شامل `SignTool=typesign`، `SignedUninstaller=yes`، `SignToolRetryCount=3`.

## ۲. متغیرهای محیطی (بدون ذخیرهٔ رمز در پروژه)

رمزها فقط از محیط خوانده می‌شوند و هیچ‌گاه در فایل‌های پروژه نوشته نمی‌شوند:

| متغیر | کاربرد |
|---|---|
| `TYPEFIXER_SIGN_PFX` | مسیر فایل `.pfx` (حالت `pfx`) |
| `TYPEFIXER_SIGN_PFX_PASSWORD` | رمز فایل PFX |
| `TYPEFIXER_SIGN_THUMBPRINT` | Thumbprint گواهی نصب‌شده در `Cert:\CurrentUser\My` یا روی توکن/HSM (حالت `store`) |
| `TYPEFIXER_SIGN_TIMESTAMP_URL` | آدرس Timestamp؛ پیش‌فرض `http://timestamp.digicert.com` |
| `TYPEFIXER_SIGN_NO_TIMESTAMP=1` | غیرفعال‌کردن Timestamp (فقط برای تست self-signed) |
| `TYPEFIXER_UPDATE_SIGN_KEY` | کلید خصوصی base64 PKCS#8 برای امضای `update.json` (Secret `UPDATE_SIGNING_KEY` در GitHub) |

`auto` (پیش‌فرض) اگر `TYPEFIXER_SIGN_PFX` یا `TYPEFIXER_SIGN_THUMBPRINT` تنظیم باشد همان حالت را انتخاب می‌کند؛ در غیر این صورت بدون امضا با هشدار می‌سازد. `-RequireSignature` در نبود امضای معتبر خطا می‌دهد.

## ۳. دستورهای محلی

### الف) گواهی تجاری به‌صورت PFX

```powershell
$env:TYPEFIXER_SIGN_PFX = 'C:\secure\typeflow-codesign.pfx'
$env:TYPEFIXER_SIGN_PFX_PASSWORD = '<password>'
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\build.ps1 -SignMode pfx -RequireSignature
```

### ب) گواهی در Certificate Store / توکن سخت‌افزاری (HSM)

Thumbprint را بدون فاصله وارد کنید؛ اگر توکن PIN بخواهد، ویندوز در زمان امضا آن را می‌پرسد:

```powershell
$env:TYPEFIXER_SIGN_THUMBPRINT = '0123456789ABCDEF0123456789ABCDEF01234567'
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\build.ps1 -SignMode store -RequireSignature
```

### ج) تست خط لوله با self-signed (بدون تأثیر روی `dist/`)

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\build.ps1 -SignMode self-signed -OutputRoot work\sign-test
```

این دستور یک گواهی موقت Code Signing می‌سازد، PFX موقت را در `work\sign-test` می‌گذارد، پس از امضا آن را حذف می‌کند و گواهی را از Certificate Store کاربر پاک می‌کند. خروجی در `work\sign-test\` است و **هرگز نباید منتشر شود**. برای بررسی:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\sign.ps1 -Action verify -AllowSelfSigned `
  -File work\sign-test\portable\TypeFixer-1.11.0-win64-portable\TypeFixer.exe
Get-Content work\sign-test\SIGNING.txt
```

### د) ساخت بدون امضا (برای توسعهٔ محلی)

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\build.ps1 -SignMode none -OutputRoot work\unsigned-test
```

### ه) تأیید امضای فایل‌ها

```powershell
# گواهی واقعی: Status باید Valid و TimeStamperCertificate موجود باشد
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\sign.ps1 -Action verify -RequireTrusted -File dist\installer\TypeFixer-1.11.0-win64-setup.exe

# بررسی سریع PowerShell
Get-AuthenticodeSignature dist\installer\TypeFixer-1.11.0-win64-setup.exe | Format-List Status, SignerCertificate, TimeStamperCertificate
```

`build.ps1` در حالت `pfx`/`store` با `-RequireSignature` انتظار `Status=Valid` و Timestamp دارد؛ در حالت `self-signed` فقط وجود `SignerCertificate` و امضای ساختاری را می‌پذیرد و در `SIGNING.txt` هشدار می‌دهد.

## ۴. Timestamp

Timestamp باعث می‌شود امضا پس از انقضای گواهی هم معتبر بماند. پیش‌فرض `http://timestamp.digicert.com` است. گزینه‌های جایگزین:

- GlobalSign: `http://timestamp.globalsign.com/tsa/r6advanced1`
- Sectigo: `http://timestamp.sectigo.com`
- Azure Trusted Signing: `http://timestamp.acs.microsoft.com`

برای تغییر: `-TimestampUrl "..."` یا متغیر `TYPEFIXER_SIGN_TIMESTAMP_URL` (در GitHub Actions می‌تواند Repository Variable باشد). برای گواهی self-signed معمولاً Timestamp عمومی رد می‌شود؛ در تست self-signed به‌صورت خودکار غیرفعال است.

## ۵. گزینه‌های امضای معتبر برای انتشار عمومی

### الف) SignPath.io — رایگان برای پروژه‌های متن‌باز (پیشنهادی برای GitHub)

SignPath یک سرویس امضای کد است که برای پروژه‌های open-source رایگان است و گواهی معتبر + Timestamp ارائه می‌دهد. مراحل کلی:

1. درخواست عضویت در برنامهٔ OSS در `signpath.io` (بررسی هویت/پروژه انجام می‌شود).
2. نصب GitHub App مربوطه روی مخزن و اتصال پروژه/سیاست امضا (Signing Policy) به workflow.
3. در GitHub Actions، آرتیفکت‌های ساخته‌شده (ZIP/Setup) با `signpath/github-action-submit-signing-request` به SignPath ارسال و نسخهٔ امضاشده دریافت می‌شود.
4. فایل‌های امضاشده را در GitHub Release منتشر کنید.

مزیت: بدون خرید گواهی و بدون نگه‌داری کلید خصوصی؛ محدودیت: نیاز به تأیید پروژه و هماهنگی workflow. در این حالت می‌توانید مراحل امضای محلی `release.yml` را با action رسمی SignPath جایگزین کنید (یا ابتدا بیلد بدون امضا با `-SignMode none` بسازید و سپس خروجی را برای امضا بفرستید). گواهی SignPath امضای Setup و فایل‌های PE را پشتیبانی می‌کند؛ برای uninstaller داخلی Inno باید سیاست امضا/ابزار مناسب هماهنگ شود (SignPath ابزار `signtool` را در اختیار می‌گذارد).

### ب) Azure Trusted Signing

سرویس ابری مایکروسافت (نیازمند اشتراک Azure، تأیید هویت سازمان/فرد و پروفایل گواهی در منطقهٔ مجاز). مزیت: کلید در HSM ابری می‌ماند و برای GitHub-hosted runner مناسب است؛ کوتاه‌مدت بودن گواهی با Timestamp جبران می‌شود. برای این حالت `signtool` + `TrustedSigningClient.dll` (یا actionهای Azure) لازم است و می‌توانید `packaging/sign.ps1` را با یک حالت `trusted-signing` گسترش دهید. در حال حاضر این حالت در اسکریپت پیاده نشده چون اشتراک Azure شما فعال نیست.

### ج) گواهی OV/EV تجاری (DigiCert/Sectigo/GlobalSign)

طبق قوانین CA/Browser Forum، کلید خصوصی گواهی‌های جدید باید در توکن سخت‌افزاری/HSM (FIPS 140-2) باشد. در نتیجه:

- روی **رایانهٔ محلی** می‌توانید از حالت `store` با Thumbprint و PIN استفاده کنید.
- روی **GitHub Actions** نمی‌توانید توکن USB را متصل کنید؛ باید از HSM ابری (Azure Key Vault/Trusted Signing) یا سرویس واسط (مثل SignPath) استفاده کنید. اگر CA فایل PFX قابل‌استفاده در CI می‌دهد، حالت `pfx` با Secrets کار می‌کند.

### د) Self-signed

فقط برای تست خط لوله و توسعه. ویندوز آن را نامعتبر/ناشناخته نمایش می‌دهد و SmartScreen را برطرف نمی‌کند؛ برای نصب بدون هشدار باید کاربر گواهی را در Trusted Root وارد کند که برای انتشار عمومی توصیه نمی‌شود.

## ۶. GitHub Actions

دو workflow اضافه شده است:

- `.github/workflows/ci.yml`: روی push/PR بیلد و ۱۵۷ تست را اجرا می‌کند (بدون امضا).
- `.github/workflows/release.yml`: روی push تگ `v*` فقط وقتی متغیر مخزن `RELEASE_AUTOMATION_ENABLED=true` باشد، یا همیشه با اجرای دستی `workflow_dispatch`:
  - Secret الزامی `UPDATE_SIGNING_KEY` را بررسی و به محیط امضا منتقل می‌کند؛ در نبود آن با پیام واضح fail می‌شود (تا مانیفست بدون امضا منتشر نشود).
  - در صورت وجود `SIGN_PFX_BASE64` و `SIGN_PFX_PASSWORD`، PFX را به فایل موقت در `RUNNER_TEMP` تبدیل می‌کند (خارج از مخزن، در پایان حتی در صورت خطا حذف می‌شود) و `build.ps1 -SignMode pfx -RequireSignature -RequireUpdateSignature` را اجرا می‌کند.
  - در نبود Secretهای Authenticode، `build.ps1 -SignMode none -RequireUpdateSignature` را اجرا می‌کند: بسته‌ها بدون Authenticode ولی مانیفست امضاشده ساخته می‌شوند.
  - امضای مانیفست را تأیید و در صورت وجود Authenticode، `Valid` + Timestamp را برای Setup بررسی می‌کند؛ سپس ZIP، Setup، `update.json`، `update.json.sig`، `SHA256SUMS.txt` و `SIGNING.txt` را به GitHub Release متصل می‌کند.

### تنظیم Secrets

در GitHub → Settings → Secrets and variables → Actions:

1. **`UPDATE_SIGNING_KEY` (الزامی):** محتوای `packaging/signing.local.update-key.txt` (base64 کلید خصوصی RSA-PSS مانیفست به‌روزرسانی) که با `packaging/update-keygen.ps1` ساخته می‌شود. جزئیات: [`updates.md`](updates.md).
2. `SIGN_PFX_BASE64` (اختیاری): خروجی Base64 فایل PFX. در PowerShell:
   ```powershell
   [Convert]::ToBase64String([IO.File]::ReadAllBytes('C:\secure\typefixer-codesign.pfx')) | Set-Clipboard
   ```
3. `SIGN_PFX_PASSWORD` (اختیاری): رمز PFX.
4. (اختیاری) Variable با نام `TYPEFIXER_SIGN_TIMESTAMP_URL` برای تغییر سرور Timestamp.

> هرگز PFX، رمز، کلید خصوصی مانیفست یا خروجی Base64 آن‌ها را در مخزن/کامیت/Issue قرار ندهید. `.gitignore` فایل‌های `*.pfx`, `*.p12`, `*.key`, `*.pem`, `*.der` و `packaging/signing.local.*` را نادیده می‌گیرد.

### انتشار

```powershell
git tag v1.11.0
git push origin v1.11.0
```

برای اجرای خودکار، ابتدا متغیر `RELEASE_AUTOMATION_ENABLED=true` را در Settings → Secrets and variables → Actions → Variables تنظیم کنید؛ در غیر این صورت Release را با `workflow_dispatch` یا `gh release create` بسازید.

پس از موفقیت workflow، Release شامل ZIP پرتابل، Setup (امضاشده در صورت وجود Secretهای Authenticode)، `update.json`، `update.json.sig`، `SHA256SUMS.txt` و `SIGNING.txt` خواهد بود. اگر از SignPath/Azure استفاده می‌کنید، مرحلهٔ «Build, optionally Authenticode-sign, sign update manifest» را با action/دستور مربوط جایگزین کنید و همچنان مراحل تأیید امضا و امضای مانیفست را نگه دارید.

## ۷. نکات SmartScreen و اعتبار

- امضای معتبر شرط لازم است اما SmartScreen بر اساس شهرت فایل/ناشر هم تصمیم می‌گیرد؛ ممکن است در روزهای اول هشدار «Windows protected your PC» دیده شود تا شهرت ساخته شود. EV/Azure/برند پایدار سریع‌تر اعتبار می‌گیرند.
- از انتشار بسته‌های self-signed به‌عنوان نسخهٔ رسمی خودداری کنید.
- همیشه `SHA256SUMS.txt` و `SIGNING.txt` را همراه Release منتشر کنید تا کاربر بتواند امضا و هش را مستقل بررسی کند.
- در صورت لو رفتن کلید PFX، فوراً گواهی را باطل (revoke) و کلید را جایگزین کنید.

## ۸. عیب‌یابی

| مشکل | علت/راه‌حل |
|---|---|
| `Certificate has no accessible private key` | PFX رمز اشتباه دارد یا گواهی Store/توکن PIN نخورده است. |
| `Signing helper failed` در ISCC | مسیر موقت امضا فاصله دارد یا wrapper اجرا نشد؛ `build.ps1` wrapper را در پوشهٔ موقت بدون فاصله کپی می‌کند؛ Temp را بررسی کنید. |
| `Status=UnknownError` در تست self-signed | طبیعی است (ریشهٔ نامعتبر)؛ فقط برای تست خط لوله. در گواهی واقعی باید `Valid` باشد. |
| `Status=NotTrusted` | زنجیرهٔ گواهی روی سیستم شناخته نشده (CA ناشناخته یا ریشه نصب نشده). |
| Timestamp خالی | سرور Timestamp در دسترس نیست یا گواهی self-signed است؛ URL را بررسی کنید. |
| `RequireSignature was set but no signing configuration` | متغیرهای محیطی PFX/Thumbprint تنظیم نشده‌اند. |
