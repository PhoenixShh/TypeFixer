# تغییرات نسخهٔ ۱.۱۱.۰: اجرای پس‌زمینه، چیدمان تازه، اعلان اختیاری، ورود Google/همگام‌سازی و بازطراحی سایت

نسخهٔ ۱.۱۱.۰ قابلیت‌های تجربهٔ کاربری و اصلاحات امنیتی/شبکه‌ای را روی ۱.۱۰.۳ اضافه می‌کند: اجرای خودکار ویندوز فقط در سینی، چیدمان فشردهٔ صفحهٔ اصلی، اعلان‌های دسکتاپ اختیاری (پیش‌فرض خاموش)، سخت‌سازی ورود Google/همگام‌سازی با App Check، سایت تازهٔ GitHub Pages و پاک‌سازی کامل آثار قدیمی.

## ۱. استارتاپ پس‌زمینه و تک‌نمونه

- `StartupService` مقدار `TypeFixer` در `HKCU\...\Run` را با آرگومان `--startup` ثبت می‌کند؛ ورودی فعلی بدون آرگومان در اجرای بعدی به‌روزرسانی می‌شود. نام‌ها و مهاجرت‌های قدیمی حذف شدند.
- `App.OnStartup` در حالت `--startup` بدون Splash، بدون نمایش پنجرهٔ اصلی و بدون Welcome اجرا می‌شود؛ آیکون سینی، میانبرها، ماشه‌ها و بررسی به‌روزرسانی فعال می‌مانند.
- قفل تک‌نمونه با رویداد `TypeFixer.ShowMainWindow.v1` تکمیل شد: اجرای دستی دوم پنجرهٔ موجود را جلو می‌آورد و خودش خارج می‌شود؛ اجرای دوم با `--startup` بی‌صدا خارج می‌شود.

## ۲. صفحهٔ اصلی

- شش ابزار «بیشتر» (تبدیل دسته‌ای، OCR تصویر، پشتیبان‌گیری، به‌روزرسانی، حساب و همگام‌سازی، دستیار هوش مصنوعی) از ستون راست به زیر کادرهای جستجو و ترجمه منتقل شدند و به‌صورت شبکهٔ ۳×۲ با آیکون و برچسب نمایش داده می‌شوند.
- اندازهٔ پیش‌فرض پنجره به ۱۱۲۰×۷۲۰ (حداقل ۹۶۰×۶۰۰) کاهش یافت؛ کادر متن ۱۳۵px و فاصله‌های ستون میانبرها فشرده شدند. `EnableContentAutoFit` و حافظهٔ پنجره حفظ شدند.
- اسکرین‌شات‌های سایت از بیلد جدید به‌روزرسانی شدند: Hero روشنِ `docs/site/hero-paper-en.png`/`hero-paper-fa.png` و گالری EN/FA در `docs/site/en/` و `docs/site/fa/`؛ `README.md`/`README.fa.md` هم به تصاویر هم‌زبان خود ارجاع می‌دهند.

## ۳. اعلان‌های دسکتاپ اختیاری

- `AppSettings.ShowDesktopNotifications` با پیش‌فرض **خاموش** اضافه شد.
- چک‌باکس «نمایش اعلان‌های دسکتاپ وقتی پنجرهٔ اصلی بسته است» در تنظیمات ← پیشرفته قرار گرفت (EN/FA).
- `TrayToast` و `App.ShowTrayBalloon` فقط وقتی این گزینه روشن باشد نمایش داده می‌شوند؛ پیام‌ها همچنان در `StatusBar` داخلی می‌مانند.

## ۴. ورود Google و همگام‌سازی Firebase

- `FirebaseAppCheckProvider` مشترک از `AiService` استخراج شد و توکن دیباگ را با کش TTL به توکن App Check تبدیل می‌کند.
- `FirebaseAuthClient` و `FirestoreRestClient` هدر `X-Firebase-AppCheck` را به‌صورت بهترین‌تلاش در `accounts:signInWithIdp`، تازه‌سازی نشست و GET/commit فایربیس‌استور می‌فرستند و در ۴۰۱ مرتبط با App Check یک‌بار با توکن تازه تکرار می‌کنند. خطای exchange در Auth/Sync غیرکشنده است تا enforcement خاموش را نشکند.
- `requestUri` ورود Firebase دقیقاً برابر `redirect_uri` (با اسلش انتهایی) شد.
- `CloudService.DescribeAuthError` و نگاشت خطاهای Sync جزئیات امن و کوتاه خطا (مثل `invalid_client`، `redirect_uri_mismatch`، محدودیت API key یا App Check) را نمایش می‌دهند.
- workflow انتشار متغیرهای App Check را می‌گیرد و `-RequireFirebase` در build بررسی می‌کند `projectId`، `apiKey` و `googleClientId` موجود باشند. بیلد ۱.۱۱.۰ با پیکربندی واقعی ساخته شد.

## ۵. پاک‌سازی کامل آثار قدیمی

- مستندات منقضی و نسخه‌های قدیمی حذف شدند؛ `architecture.md`، `ux-design.md`، `firebase.md`، `ocr.md`، `updates.md`، `signing.md`، `testing.md`، `build-and-release.md` و `limitations.md` بازنویسی و از ارجاع‌های قدیمی پاک شدند.
- کد سازگاری قدیمی حذف شد: نشانگرهای پرتابل قدیمی، مهاجرت پوشهٔ داده و مقدار Run قدیمی، فرمت‌های بکاپ قدیمی و entropyهای DPAPI قدیمی، و پاک‌سازی‌های نصب‌کننده. `.gitignore` و ورک‌فلو نیز از نام‌ها/ارجاعات قدیمی پاک شدند.
- پوشه‌های `previews/` و `mockups/` (شامل موکاپ‌های نسخه‌های قدیمی) حذف شدند؛ READMEها به اسکرین‌شات‌های `docs/site/` اشاره می‌کنند.
- نام‌های داخلی `TypeFlow.*` (namespace/پروژه/solution) طبق تصمیم شما حفظ شدند. تاریخچهٔ Git برای حذف مستندات/ارجاعات قدیمی بازنویسی می‌شود.

## ۶. سایت GitHub Pages

- `docs/index.html`، `docs/privacy.html`، `docs/site.css` و `docs/site.js` از نو طراحی شدند: تم تیرهٔ گرم و محصول‌محور، فونت محلی Vazirmatn، Hero دوستونه با قاب پنجره، نوار آمار، Bento قابلیت‌ها، گالری تعاملی اسکرین‌شات، کارت‌های دانلود، بخش حریم خصوصی و فوتر.
- سوییچ EN/FA با `lang/dir` صحیح، ذخیره در localStorage و پارامتر `?lang=fa|en`؛ منوی موبایل؛ CSP متای فقط منابع محلی؛ `referrer=no-referrer`؛ تصاویر بهینه و Social Preview جدید ۱۲۰۰×۶۳۰.
- صفحهٔ Privacy هم‌سبک با فهرست مطالب و پوشش App Check/Auth/Firestore به‌روزرسانی شد.

## ۷. امنیت و انتشار

- Actionهای CI/Release به commit SHA پین شدند؛ `persist-credentials: false`؛ مجوزهای workflow حداقلی و job انتشار با `contents: write`.
- `.github/dependabot.yml` برای NuGet، npm و GitHub Actions؛ `package-lock.json` برای تابع ابری و override `uuid` باعث `npm audit` با ۰ آسیب‌پذیری شد؛ `dotnet list package --vulnerable --include-transitive` نیز بستهٔ آسیب‌پذیر نداشت.
- `.gitignore` فایل `.gh-token*` را نادیده می‌گیرد؛ `SECURITY.md` برای ۱.۱۱.x به‌روزرسانی شد.
- اسکن کامل امنیتی Mimosa روی کل مخزن اجرا شد: deep (با و بدون focusFiles) و normal، هر کدام ۰ یافته و ۲۴۵ بسته / ۰ advisory؛ خلاصه و محدودیت coverage گراف فراخوانی در [`evidence/1.11.0/mimosa-security-scan.txt`](evidence/1.11.0/mimosa-security-scan.txt).
- نسخه در csprojها، manifest، build script، installer و READMEها به `1.11.0` رسید؛ یادداشت‌های انتشار ۱.۱۱.۰ دوزبانه شدند و توضیحات Releaseهای ۱.۱۰.۱ تا ۱.۱۰.۳ هم در GitHub دوزبانه ویرایش می‌شوند.

## ۸. آزمون و بسته

- `dotnet test` → **۱۶۱ PASS / ۰ FAIL** (چهار تست تازه در `ReleaseHardeningTests`)؛ `node --test` → **۵ PASS**.
- آزمون پس‌زمینه روی بستهٔ پرتابل → `STARTUP_TEST_PASS` ([`evidence/1.11.0/startup.txt`](evidence/1.11.0/startup.txt)).
- build با `-RequireFirebase` و کلید امضا → `UPDATE_MANIFEST_SIGNATURE=VALID`؛ هش‌ها در [`evidence/1.11.0/package-hashes.txt`](evidence/1.11.0/package-hashes.txt).
- محدودیت: ورود واقعی Google و استقرار تابع ابری به ترتیب نیاز به تعامل کاربر و زیرساخت Firebase Blaze دارند؛ جزئیات در `limitations.md` و `firebase.md`.
