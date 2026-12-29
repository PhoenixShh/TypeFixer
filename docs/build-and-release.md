# ساخت، بسته‌بندی و انتشار TypeFixer 1.11.0

## ۱. ساخت و آزمون

```powershell
dotnet build TypeFlow.slnx -c Release
dotnet test tests/TypeFlow.Tests/TypeFlow.Tests.csproj -c Release
node --check firebase/functions/index.js
node --test firebase/functions/appcheck.test.js
```

- خروجی ریلیس: `src/TypeFlow.App/bin/Release/net10.0-windows10.0.19041.0/TypeFixer.exe`.
- نام فایل‌های پروژه و namespaceهای داخلی `TypeFlow.*` حفظ شده‌اند؛ نام اسمبلی/محصول `TypeFixer` و نسخه `1.11.0` است.
- پیش‌نیاز ساخت نصب‌کننده: Inno Setup 6 (`%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe`).
- بازتولید آیکون (اختیاری): `python -I packaging/make-icon.py` (نیازمند Pillow).

## ۲. اسکریپت ساخت کامل

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File packaging/build.ps1 `
  -SignMode none -RequireUpdateSignature -RequireFirebase `
  -ReleaseNotesFile docs/release-notes.md `
  -FirebaseConfig C:\secure\firebase.local.json `
  -UpdateSignKeyFile C:\secure\signing.local.update-key.txt
```

ترتیب کارها:
1. اجرای همهٔ آزمون‌ها.
2. publish پرتابل تک‌فایل self-contained با `-p:UpdateRepository=<repo>`.
3. امضای Authenticode در صورت فعال بودن `-SignMode pfx|store` و `-RequireSignature`.
4. کپی README پرتابل و THIRD-PARTY-NOTICES، حذف پوشه‌های اضافهٔ Tesseract و ساخت نشانگر `TypeFixer.portable` (بدون پوشهٔ `data`).
5. ساخت ZIP پرتابل با `includeBaseDirectory: true`.
6. کامپایل `packaging/inno/TypeFixer.iss` با `/DPortableExe` و `/DAppVersion`.
7. تولید `update.json` با `UpdateSigner` و امضا/تأیید آن.
8. نوشتن `SHA256SUMS.txt` و `SIGNING.txt`.
9. در صورت `-RequireFirebase`، نبود حداقل `projectId`/`apiKey`/`googleClientId` باعث توقف build می‌شود.

### پارامترها و متغیرها
- `-UpdateRepository owner/repo` (پیش‌فرض `PhoenixShh/TypeFixer`)، `-SignMode`، `-RequireSignature`، `-OutputRoot`، `-TimestampUrl`، `-NoTimestamp`، `-UpdateSignKeyFile`، `-RequireUpdateSignature`، `-ReleaseNotesFile`، `-FirebaseConfig`، `-RequireFirebase`.
- امضای Authenticode: `TYPEFIXER_SIGN_PFX`، `TYPEFIXER_SIGN_PFX_PASSWORD`، `TYPEFIXER_SIGN_THUMBPRINT`، `TYPEFIXER_SIGN_TIMESTAMP_URL`.
- کلید مانیفست: `TYPEFIXER_UPDATE_SIGN_KEY` (base64 PKCS#8) یا `-UpdateSignKeyFile`.
- Firebase: `packaging/firebase.local.json` یا `-FirebaseConfig` یا متغیرهای `TYPEFIXER_FIREBASE_*` (جزئیات در [`firebase.md`](firebase.md)).
- workflow `release.yml` این مقادیر را از GitHub Variables/Secrets تأمین می‌کند و Actionها به commit SHA پین شده‌اند.

## ۳. خروجی‌های ۱.۱۱.۰

| فایل | اندازه (بایت) | SHA-256 |
|---|---:|---|
| `TypeFixer-1.11.0-win64-setup.exe` | ۱۵۹٬۰۳۴٬۳۷۳ | `2013f8b91acc4a18c183ad543e7ef073a4ff93a6467768477dc2ad250756bb0a` |
| `TypeFixer-1.11.0-win64-portable.zip` | ۱۶۳٬۵۷۳٬۱۵۱ | `3fff730f63cdfa3029ddfee7e4e80f89fff71b6cc9a123793d6be97d77fe5fc5` |
| `update.json` | ۴٬۸۸۷ | `d53f23153b0782e172143811e1d6773264795fb63768bb4796d2e7930d294934` |
| `update.json.sig` | ۶۸۴ | `0595d0b7a1cc9ae00b14ae678929a30546804a89a2f6668016903ba990cfa89a` |
| `TypeFixer.exe` داخل بستهٔ پرتابل | ۱۹۴٬۵۸۸٬۷۴۷ | `f45e950f5aac59991d203dcfc6c1fd4f34c1e1f8d46ce4ff5cbe3b4604c05d25` |

- `update.json` با مخزن `PhoenixShh/TypeFixer`، نسخهٔ `1.11.0`، برچسب `v1.11.0` و یادداشت‌های دوزبانه (۱٬۶۶۰ نویسه) ساخته شد؛ امضای آن `VALID` است.
- بسته‌ها بدون Authenticode هستند؛ `SIGNING_MODE=none`. هش‌ها در `SHA256SUMS.txt` و `SIGNING.txt` آمده‌اند.
- Releaseهای ۱.۱۰.۱، ۱.۱۰.۲ و ۱.۱۰.۳ در GitHub حفظ می‌شوند؛ `dist/` در Git ردیابی نمی‌شود.
- تأیید: ۱۶۱ تست واحد PASS، ۵ تست Node PASS، مانیفست `VALID`، آزمون پس‌زمینه PASS؛ جزئیات در [`testing.md`](testing.md) و [`evidence/1.11.0/`](evidence/1.11.0/).

## ۴. بستهٔ پرتابل

```
TypeFixer-1.11.0-win64-portable/
├─ TypeFixer.exe              تک‌فایل self-contained (مدل‌ها و کتابخانه‌های OCR جاسازی‌شده)
├─ TypeFixer.portable         نشانگر حالت پرتابل (خالی)
├─ README-PORTABLE.txt
└─ THIRD-PARTY-NOTICES.txt
```

- با وجود `TypeFixer.portable` یا آرگومان `--portable`، دادهٔ کاربر در پوشهٔ `data` کنار exe می‌ماند.
- داده‌های OCR در اولین استفاده در `<data>/ocr/{tessdata,native/x64}` استخراج می‌شوند.

## ۵. نصب‌کننده

`packaging/inno/TypeFixer.iss` (UTF-8، متن‌ها ASCII):
- `AppId` ثابت `{8E3B0D4F-2C6A-4D9B-9F5E-6A1B7C2D8E4F}` برای ارتقای نسخه‌های ۱.۱۰.x به بعد حفظ شده است.
- `PrivilegesRequired=lowest`، `DefaultDirName={localappdata}\Programs\TypeFixer`، `UsePreviousAppDir=no`، `AppMutex=TypeFixer.SingleInstance.v1`، `CloseApplications=yes`.
- `PrepareToInstall`: اگر رکورد Uninstall همین AppId با `DisplayName` شامل `TypeFixer` وجود داشته باشد، نسخهٔ قبلی را بی‌صدا حذف می‌کند. اگر مقدار Run `TypeFixer` وجود داشته باشد، پس از نصب با `"{app}\TypeFixer.exe" --startup` بازنویسی می‌شود تا اجرای پس‌زمینه حفظ شود.
- فایل‌ها: `TypeFixer.exe`، `README-INSTALLED.txt` (به نام `README.txt`) و `THIRD-PARTY-NOTICES.txt`.
- `[Registry]`: مقدار Run `TypeFixer` هنگام ارتقا و حذف آن هنگام Uninstall.
- نصب‌کننده رابط انگلیسی دارد.

## ۶. همگام‌سازی نسخهٔ بعدی

`TypeFlow.App.csproj` (`Version`/`FileVersion`/`AssemblyVersion`/`Product`)، `TypeFlow.Core.csproj`، `assets/app.manifest`، `packaging/build.ps1` (`$version`)، `packaging/inno/TypeFixer.iss` (`AppVersion`)، `packaging/README-*.txt`، `docs/release-notes*.md`، `docs/changes-*.md`، READMEها و هش‌های بالا را همگام کنید. در صورت تغییر مخزن `-UpdateRepository` را بدهید؛ در صورت تغییر لوگو `assets/TypeFixer.ico` را بازتولید کنید.
