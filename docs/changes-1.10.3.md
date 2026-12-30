# تغییرات نسخهٔ ۱.۱۰.۳: سخت‌سازی Firebase، حذف ZIP جامع و پاک‌سازی هویت/مستندات

نسخهٔ ۱.۱۰.۳ یک وصلهٔ امنیتی و نگه‌داری است: تابع ابری AI حالا App Check را اجباری بررسی می‌کند، اپ هدر App Check را در مسیر تابع می‌فرستد، قوانین Firestore سخت‌تر شده‌اند، Firebase Hosting قدیمی حذف و سایت پروژه به GitHub Pages منتقل شده است. ZIP کامل از Releaseها و READMEها حذف شد، نام نویسنده به PhoenixDev اصلاح شد و READMEهای فارسی/انگلیسی بازنویسی شدند.

## ۱. امنیت Firebase

- **تابع ابری `typefixerAi`:** ماژول `firebase/functions/appcheck.js` هدر `X-Firebase-AppCheck` را می‌خواند و با `getAppCheck().verifyToken` بررسی می‌کند؛ `REQUIRE_APP_CHECK` پیش‌فرض `true` است و درخواست بدون توکن یا با توکن نامعتبر با `401 app_check_required` / `401 app_check_invalid` رد می‌شود. بررسی App Check پس از تأیید ID Token و `email_verified` و پیش از مصرف سهمیه انجام می‌شود. تست‌های Node با `node --test` اضافه شدند (۵ تست).
- **اپ:** مسیر `RunCloudAsync` در `AiService` توکن App Check را با همان `GetAppCheckTokenAsync` موجود می‌گیرد، در هدر `X-Firebase-AppCheck` می‌فرستد و در ۴۰۱ مربوط به App Check یک‌بار توکن را نو و درخواست را تکرار می‌کند؛ خطای App Check تابع به `AppCheckFailed` نگاشت می‌شود. آزمون واحد جدید `AiServiceCloudFunctionSendsAndRetriesAppCheck` اضافه شد (۱۵۸ تست).
- **Firestore Rules:** اعتبارسنجی `revision <= 2e9`، `size` صحیح ۰ تا ۱۶MiB، `updatedAt` رشتهٔ حداکثر ۶۴ نویسه، `deviceId` رشتهٔ حداکثر ۱۲۸ نویسه و محدودکردن طول/قالب `chunkId` اضافه شد؛ ساختار دادهٔ موجود تغییر نکرد.
- **Hosting:** پوشهٔ `firebase/hosting` و بخش `hosting` از `firebase.json` حذف شد؛ سایت پروژه اکنون با GitHub Pages از `docs/` سرو می‌شود و ایمیل شخصی از صفحهٔ عمومی حذف شد.
- **محدودیت باقی‌مانده:** توکن دیباگ App Check در باینری دسکتاپ قابل استخراج است (چون Windows attestation ندارد) و Client Secret اپ Desktop طبق مدل Google عمومی است؛ چک‌لیست محدودسازی API key، هشدار بودجه و چرخش توکن در `docs/firebase.md` آمده است.

## ۲. حذف ZIP جامع و Build from source

- دارایی‌های `TypeFixer-*-complete.zip` از Releaseهای ۱.۱۰.۱ و ۱.۱۰.۲ حذف شد و مرحلهٔ ساخت ZIP از `.github/workflows/release.yml` برداشته شد.
- `docs/rebuild-from-zero.md` حذف و بخش Build from source و همهٔ لینک‌های آن از READMEهای انگلیسی/فارسی و `docs/README.md` پاک شد. مستندات فنی `build-and-release`، `updates` و `signing` برای نگهداری باقی ماندند.
- یادداشت‌های ۱.۱۰.۲ که به ساخت ZIP اشاره داشتند، در `docs/changes-1.10.2.md` و `docs/release-notes.md` اصلاح شدند.

## ۳. هویت، README و سایت

- نام نویسنده/مالک در LICENSE، READMEها و سایت به **PhoenixDev** (`https://github.com/PhoenixShh`) تغییر کرد؛ همهٔ ارجاع‌های `PhoenixDev` از فایل‌ها حذف شدند. تاریخچهٔ Git هم برای اصلاح author/committer بازنویسی و force-push شد.
- README انگلیسی و فارسی بازنویسی شدند: بنر، نشان‌ها، جدول قابلیت‌ها، دانلود فقط نصب‌کننده/پرتابل با هش، شروع سریع، تصاویر، امنیت، مستندات و مجوز؛ بدون بخش Build from source و بدون ZIP کامل.
- سایت پروژه با GitHub Pages در `docs/index.html` ساخته شد: صفحهٔ لندینگ دوزبانهٔ انگلیسی/فارسی با سوییچ زبان، تم تیرهٔ کهربایی، CTA دانلود، کارت‌های قابلیت، اسکرین‌شات‌ها، بخش امنیت و لینک GitHub؛ `docs/privacy.html` سیاست حریم خصوصی را بدون ایمیل شخصی ارائه می‌کند. آدرس سایت: `https://phoenixshh.github.io/TypeFixer/`.

## ۴. نسخه، آزمون و بسته

- نسخه به `1.10.3` / `1.10.3.0` در `TypeFlow.App.csproj`، `TypeFlow.Core.csproj`، `assets/app.manifest`، `packaging/build.ps1` و `packaging/inno/TypeFixer.iss` ارتقا یافت.
- `dotnet build TypeFlow.slnx -c Release --no-incremental` → ۰ هشدار/۰ خطا؛ `dotnet test` → **۱۵۸ PASS / ۰ FAIL**؛ `node --test firebase/functions/appcheck.test.js` → **۵ PASS**.
- ساخت/بسته‌بندی با `-ReleaseNotesFile docs/release-notes-1.10.3.md`، کلید محلی و پیکربندی Firebase → `UPDATE_MANIFEST_SIGNATURE=VALID`.

| بسته | اندازه (بایت) | SHA-256 |
|---|---:|---|
| `dist/installer/TypeFixer-1.10.3-win64-setup.exe` | ۱۵۹٬۰۲۶٬۸۰۵ | `d1c197b0038235090bdf5a30babda6436733bb03d1b5621afbec960cde887fa3` |
| `dist/portable/TypeFixer-1.10.3-win64-portable.zip` | ۱۶۳٬۵۷۰٬۴۰۲ | `869438bd6cf03fb73ed51f9bdfb5e0e066e2de6e8b4ee1d65de1ea69875d58d7` |
| `dist/update.json` | ۱٬۰۸۱ | `21541734ce8f9314a05c18d69afe5eeff377eb044752fa8a9dcd238bbe18e6a9` |
| `dist/update.json.sig` | ۶۸۴ | `e790f310446faa7dafb2d444747f4c674cd64afddf527029669f0b7d008aaaa0` |

- آزمون زندهٔ به‌روزرسانی ۱.۱۰.۲ → ۱.۱۰.۳ و انتشار Release `v1.10.3` در `docs/evidence/1.10.3/` ثبت شده است.

## ۵. محدودیت‌ها

- بسته‌های ۱.۱۰.۳ بدون Authenticode هستند؛ مانیفست به‌روزرسانی امضا شده است.
- تابع ابری با App Check روی پروژهٔ واقعی Firebase دیپلوی/آزمون نشد (`functionsDeployed=false`)؛ منطق با تست‌های Node و تست واحد اپ پوشش داده شد.
- کلیدهای واقعی سرویس‌های ابری و ورود Google همچنان روی این ماشین آزمون نشده‌اند؛ جزئیات در `docs/limitations.md`.
