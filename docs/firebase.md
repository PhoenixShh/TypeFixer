# اتصال Firebase و هوش مصنوعی — راهنمای راه‌اندازی

این سند تنظیمات سمت Google/Firebase و ساخت TypeFixer با قابلیت‌های ابری را توضیح می‌دهد. همهٔ قابلیت‌های ابری **اختیاری** هستند: بدون `packaging/firebase.local.json` برنامه بدون خطا ساخته می‌شود و ابزارهای محلی، Ollama و کلیدهای شخصی کار می‌کنند.

> دسترسی به Firebase/Gemini و پرداخت Google Cloud از ایران ممکن است محدود باشد و به VPN و حساب بین‌المللی نیاز داشته باشد. پلن Blaze فقط برای Cloud Functions لازم است؛ همگام‌سازی و Firebase AI Logic روی Spark کار می‌کنند.

## ۱. پروژه و سرویس‌ها

1. در [Firebase Console](https://console.firebase.google.com/) پروژه بسازید (مثلاً `typefixer-prod`).
2. Project settings ← General ← Your apps ← **Web** را ثبت کنید و `projectId` و `apiKey` (کلید عمومی وب) را بردارید.
3. **Authentication** ← Get started ← Sign-in method ← **Google** را فعال کنید.
4. **Firestore Database** ← Create database ← Production mode ← منطقهٔ نزدیک (مثلاً `eur3` یا `us-central1`).
5. برای Cloud Functions در Usage and billing پلن **Blaze** را فعال کنید (سهمیهٔ رایگان ماهانه دارد).

## ۲. OAuth Client برای ورود دسکتاپ

1. در [Google Cloud Console](https://console.cloud.google.com/) همان پروژه: APIs & Services ← OAuth consent screen (External؛ Scopes: `openid`, `email`, `profile`؛ در حالت Testing ایمیل خودتان را در Test users بگذارید).
2. Credentials ← Create credentials ← OAuth client ID ← Application type: **Desktop app**.
3. `Client ID` و `Client secret` را در فایل محلی git-ignored نگه دارید؛ هرگز در مخزن قرار ندهید.
4. Redirect loopback (`http://127.0.0.1:<port>/`) برای Desktop clientها خودکار مجاز است؛ نیازی به ثبت دستی پورت نیست.
5. در **Google Auth Platform** ← Branding اطلاعات برنامه، لینک سایت (`https://phoenixshh.github.io/TypeFixer/`) و سیاست حریم خصوصی (`/privacy.html`) را وارد و دامنه را در Authorized domains اضافه کنید. سپس در **Audience** روی **Publish app** بزنید تا Production شود؛ در Testing توکن تازه‌سازی پس از ۷ روز منقضی می‌شود.
6. اگر در Google Cloud **API key** را محدود می‌کنید، این APIها را برای همان کلید مجاز کنید: Identity Toolkit API، Token Service API، Cloud Firestore API، Firebase App Check API، Firebase AI Logic/Generative Language API و در صورت استفاده Cloud Functions API.

## ۳. قوانین Firestore و تابع ابری

پیش‌نیاز: Node.js 20+، `firebase-tools` و `firebase login`.

```powershell
cd firebase
Copy-Item .firebaserc.example .firebaserc   # مقدار پروژه را جایگزین کنید
firebase deploy --only firestore:rules,firestore:indexes
# سایت پروژه روی GitHub Pages است؛ Firebase Hosting حذف شده است.
```

تابع ابری `typefixerAi` به‌صورت پیش‌فرض App Check را اجباری بررسی می‌کند (`REQUIRE_APP_CHECK=true`). اپ در مسیر تابع، AI Logic و درخواست‌های Auth/Firestore (در صورت پیکربندی) هدر `X-Firebase-AppCheck` را می‌فرستد و در ۴۰۱ مرتبط با App Check یک‌بار توکن را نو و درخواست را تکرار می‌کند.

### حالت الف: تابع ابری با Gemini Developer API
```powershell
firebase functions:secrets:set GEMINI_API_KEY
cd functions
Copy-Item .env.example .env    # AI_PROVIDER=gemini ، AI_MODEL=gemini-3.5-flash-lite ، AI_DAILY_QUOTA=80
npm install
cd ..
firebase deploy --only functions:typefixerAi
```

### حالت ب: تابع ابری با Vertex AI
1. **Vertex AI API** را فعال کنید.
2. به Service Account پیش‌فرض Cloud Functions نقش `roles/aiplatform.user` بدهید.
3. در `firebase/functions/.env` مقدار `AI_PROVIDER=vertex` بگذارید و دوباره تابع را دیپلوی کنید؛ Secret `GEMINI_API_KEY` لازم نیست.

`AI_PROVIDER` و سهمیه‌ها هنگام دیپلوی خوانده می‌شوند. سقف روزانهٔ هر کاربر با `AI_DAILY_QUOTA` (پیش‌فرض ۸۰) و سقف کلی پروژه با `AI_GLOBAL_DAILY_QUOTA` (پیش‌فرض ۵۰۰) کنترل می‌شود؛ سند سهمیهٔ هر کاربر زیر `users/{uid}/aiQuota/{yyyy-mm-dd}` و سند کلی در `system/aiQuota` فقط با Admin SDK نوشته می‌شوند.

### حالت پ: Firebase AI Logic — AI با حساب Google، بدون کلید
1. در Firebase Console → **AI Logic** → **Get started** → **Gemini Developer API** (سهمیهٔ رایگان، بدون Billing). کنسول APIهای لازم را فعال و کلید Gemini را سمت سرور می‌سازد؛ این کلید هرگز در برنامه نیست.
2. برنامه با `Authorization: Firebase <ID token>`، `x-goog-api-key` (کلید عمومی وب) و `X-Firebase-AppCheck` به `https://firebasevertexai.googleapis.com/v1beta/projects/{projectId}/models/{model}:generateContent` درخواست می‌زند.
3. پیش‌نیاز: ورود Google (بخش ۲). توکن ID خودکار تازه و در ۴۰۱ یک‌بار نوسازی می‌شود.
4. اگر AI Logic فعال نشده باشد، پاسخ ۴۰۳/سرویس غیرفعال و پیام `AiErrorServiceNotEnabled` نمایش داده می‌شود.
5. **App Check:** کنسول پس از Get started آن را برای AI Logic اجباری می‌کند. اپ دسکتاپ attestation ندارد و از **debug token** استفاده می‌کند:
   - `firebase appcheck:debugtokens:create --app <APP_ID> --display-name "TypeFixer desktop"` و ثبت UUID در `appCheckDebugToken` و `appCheckAppId` در `firebase.local.json`.
   - برنامه توکن دیباگ را با `POST https://content-firebaseappcheck.googleapis.com/v1/projects/{projectNumber}/apps/{appId}:exchangeDebugToken?key={apiKey}` و بدنهٔ `{"debug_token":"…"}` به توکن کوتاه‌عمر تبدیل و در `X-Firebase-AppCheck` می‌فرستد؛ TTL حدود ۳۶۰۰ ثانیه و کش تا نیمهٔ TTL است.
   - چرخش/ابطال: `firebase appcheck:debugtokens:list --app <APP_ID>`، `delete <tokenId> --app <APP_ID>`، ساخت توکن تازه، به‌روزرسانی config و بازساخت بسته. توکن دیباگ اعتبارنامهٔ کلاینتی است، نه کلید سرور.
   - بدون توکن معتبر: `AiErrorAppCheckFailed`.
6. خطاهای دیگر: ۴۰۱/۴۰۳ → ورود مجدد یا App Check؛ ۴۰۴ → مدل پیدا شد یا مدل دیگری انتخاب کنید؛ ۴۲۹ → پایان سهمیهٔ روزانه؛ ۴۰۰ با پیام منطقه → `RegionBlocked`؛ ۵xx → سرویس شلوغ.

## ۴. پیکربندی و ساخت

`packaging/firebase.example.json` را به `packaging/firebase.local.json` (git-ignored) کپی و پر کنید:

```json
{
  "projectId": "typefixer-prod",
  "apiKey": "AIza...Web API Key...",
  "googleClientId": "123456789012-....apps.googleusercontent.com",
  "googleClientSecret": "GOCSPX-...",
  "functionsRegion": "us-central1",
  "functionsUrl": "",
  "functionsDeployed": false,
  "appCheckAppId": "1:123456789012:web:abcdef0123456789abcdef",
  "appCheckDebugToken": "00000000-0000-4000-8000-000000000000"
}
```

`functionsUrl` خالی باشد تا خودکار `https://{region}-{projectId}.cloudfunctions.net/typefixerAi` ساخته شود. `functionsDeployed` پیش‌فرض `false` است؛ تا وقتی `true` نشود گزینهٔ «تابع ابری Firebase» نمایش داده نمی‌شود.

ساخت با پیکربندی:
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\build.ps1 -SignMode none -RequireUpdateSignature -RequireFirebase
```
یا با متغیرهای محیطی: `TYPEFIXER_FIREBASE_PROJECT_ID`، `_API_KEY`، `_GOOGLE_CLIENT_ID`، `_GOOGLE_CLIENT_SECRET`، `_FUNCTIONS_REGION`، `_FUNCTIONS_URL`، `_FUNCTIONS_DEPLOYED`، `_APPCHECK_APP_ID`، `_APPCHECK_DEBUG_TOKEN`.

این مقادیر به‌صورت `AssemblyMetadata` در `TypeFlow.Core` جاسازی می‌شوند. در GitHub Actions، workflow `release.yml` این متغیرها را از Settings ← Secrets and variables ← Actions می‌گیرد: `FIREBASE_PROJECT_ID`، `FIREBASE_API_KEY`، `FIREBASE_GOOGLE_CLIENT_ID`، `FIREBASE_FUNCTIONS_REGION`، `FIREBASE_FUNCTIONS_URL`، `FIREBASE_FUNCTIONS_DEPLOYED`، `FIREBASE_APPCHECK_APP_ID` (Variables) و `FIREBASE_GOOGLE_CLIENT_SECRET`، `FIREBASE_APPCHECK_DEBUG_TOKEN` (Secrets). `-RequireFirebase` باعث می‌شود build در صورت نبود حداقل projectId/apiKey/googleClientId متوقف شود.

**هرگز** کلید Gemini، Service Account JSON، رمز PFX یا توکن GitHub را در `firebase.local.json` یا مخزن قرار ندهید.

## ۵. استفاده در برنامه

- **حساب Google:** پنجرهٔ «حساب و همگام‌سازی» → «ورود با Google» مرورگر سیستم را باز می‌کند. نشست با DPAPI در `firebase-session.bin` ذخیره و با «خروج» پاک می‌شود.
- **همگام‌سازی:** اختیاری و سرتاسری رمزگذاری‌شده. عبارت عبور یک‌بار پرسیده می‌شود؛ کلید مشتق‌شده (PBKDF2-SHA256، ۶۰۰٬۰۰۰ تکرار) با DPAPI در `sync-state.bin` می‌ماند. داده‌ها با AES-256-GCM + GZip رمز و در `users/{uid}/sync/state` و در صورت حجم زیاد در تکه‌های `r{rev}-{i}` ذخیره می‌شوند. همگام‌سازی خودکار پس از تغییر تنظیمات/متن‌ها با تأخیر ۵ ثانیه اجرا می‌شود.
- **هوش مصنوعی:** رضایت صریح لازم است؛ پرووایدرهای داخلی (Gemini، OpenAI، Groq، DeepSeek، OpenRouter، xAI، Ollama)، پرووایدر کاستوم OpenAI-compatible، AI با حساب Google (`firebase`) و در صورت `functionsDeployed=true` تابع ابری. کلید هر پرووایدر جداگانه با DPAPI در `ai-key-<id>.bin` ذخیره می‌شود و فقط به همان پرووایدر می‌رود.
- **OCR:** دکمه‌های «اصلاح با AI»، «ترجمه با AI» و «استخراج با AI» در پنجرهٔ OCR؛ تصویر کوچک‌شده فقط با رضایت ارسال می‌شود.

## ۶. مدل امنیتی

- **کلاینت:** فقط شناسه‌های عمومی Firebase و OAuth Desktop در باینری‌اند. Client secret اپ Desktop طبق مدل امنیتی Google محرمانه نیست اما از مسیر متغیر محیطی MSBuild به بیلد می‌رود؛ هرگز از Web Client Secret یا Service Account استفاده نکنید.
- **App Check:** توکن دیباگ و API key وب اعتبارنامهٔ کلاینتی‌اند و در بیلد عمومی قابل استخراج‌اند؛ با محدودکردن API key، enforcement روی AI Logic/تابع، سقف سهمیه و چرخش توکن مهار می‌شوند. برای Auth/Firestore هدر App Check به‌صورت بهترین‌تلاش فرستاده می‌شود تا خطای موقت exchange ورود/همگام‌سازی را نشکند؛ اگر enforcement روشن باشد، توکن معتبر لازم است.
- **Firestore Rules:** فقط مالک `users/{uid}/sync/...` می‌تواند بخواند/بنویسد؛ `aiQuota` و `system/aiQuota` از کلاینت غیرقابل‌نوشتن‌اند و سایر مسیرها deny هستند.
- **تابع ابری:** `verifyIdToken(..., true)`، الزام `email_verified`، بررسی `X-Firebase-AppCheck` با `getAppCheck().verifyToken` (`REQUIRE_APP_CHECK` پیش‌فرض `true`؛ ۴۰۱ `app_check_required`/`app_check_invalid`)، سقف ۸۰۰۰ نویسه، سهمیهٔ روزانه با تراکنش Firestore و بدون لاگ متن کاربر.
- **چک‌لیست انتشار Firebase:**
  - API key را به APIهای لازم محدود کنید (Identity Toolkit، Token Service، Firestore، App Check، AI Logic و در صورت استفاده Cloud Functions).
  - برای AI Logic و تابع ابری App Check را اجباری نگه دارید؛ توکن دیباگ را پس از انتشار در صورت نیاز بچرخانید (بیلدهای قدیمی با توکن قبلی از AI Logic محروم می‌شوند).
  - بودجه/هشدار هزینهٔ Google Cloud را تنظیم کنید.
  - قوانین Firestore را همراه هر تغییر دیپلوی کنید و دسترسی کاربر دیگر را با ۴۰۳ بسنجید.
  - در صورت افشای توکن دیباگ، کلید Gemini یا کلید امضای به‌روزرسانی، آن را باطل/عوض و بیلد جدید منتشر کنید.
  - متن کاربر، ID Token، کلیدها و توکن دیباگ را در لاگ یا Issue عمومی قرار ندهید.
  - عبارت عبور همگام‌سازی هرگز ارسال یا ذخیره نمی‌شود؛ Firebase فقط بایت‌های رمزشده و متادیتا را می‌بیند.

## ۷. آزمون زنده و عیب‌یابی

1. ورود Google: مرورگر باز شود، پس از ورود ایمیل نمایش داده شود؛ «خروج» نشست را پاک کند.
2. همگام‌سازی: در پروفایل A «همگام‌سازی اکنون» و تعیین عبارت عبور؛ در پروفایل B با `--data` جدا ورود و همان عبارت؛ تغییر هم‌زمان باید merge شود. اجرای دوباره بدون پرسیدن عبارت باید `UpToDate` بدهد.
3. عبارت اشتباه باید پیام روشن و کارت «جای‌گذاری دادهٔ ابری با دادهٔ این دستگاه» را نشان دهد.
4. قوانین: با توکن کاربر دیگر، خواندن `users/UID1/sync/state` باید ۴۰۳ بدهد.
5. AI: بدون رضایت پیام رضایت؛ سپس با رضایت و کلید/حساب Google، ترجمه/اصلاح/بازنویسی/خلاصه‌سازی و «استخراج با AI».
6. بیلد بدون Firebase: پنجرهٔ حساب پیام «بدون پیکربندی Firebase» را نشان دهد و ابزارهای محلی عادی کار کنند.

| پیام/نشانه | علت احتمالی | راه‌حل |
|---|---|---|
| `redirect_uri_mismatch` یا `invalid_client` | OAuth client از نوع اشتباه یا Consent ناقص | OAuth client را Desktop app بسازید و Client ID/Secret را درست وارد کنید |
| `INVALID_IDP_RESPONSE` | Google provider در Firebase فعال نیست یا client در پروژهٔ دیگری است | Google sign-in را در Firebase Auth فعال و از client همان پروژه استفاده کنید |
| `PERMISSION_DENIED` | قوانین Firestore دیپلوی نشده، uid متفاوت است یا App Check رد کرده | `firebase deploy --only firestore:rules`، خروج/ورود مجدد و بررسی App Check |
| `NOT_FOUND` / ۴۰۴ روی تابع | تابع دیپلوی نشده، `functionsDeployed=false` یا region اشتباه | `firebase deploy --only functions:typefixerAi` و بررسی `functionsRegion` |
| ۴۲۹ سهمیه | سقف روزانهٔ سرور یا سهمیهٔ پرووایدر | فردا تلاش کنید یا `AI_DAILY_QUOTA`/سهمیهٔ مدل را بررسی کنید |
| «کلید API ذخیره نشده است» | برای پرووایدر انتخابی کلیدی ذخیره نشده یا باطل شده | «افزودن یا تغییر کلید» و «آزمایش کلید» |
| «کلید API نامعتبر یا دسترسی رد شد» | کلید اشتباه/منقضی یا پرووایدر اشتباه | کلید همان پرووایدر را دوباره وارد کنید |
| «مدل پیدا نشد» | نام مدل در آن پرووایدر وجود ندارد | مدل را از فهرست رسمی بردارید یا پیش‌فرض را بازگردانید |
| «سرویس‌دهنده موقتاً در دسترس نیست» | شلوغی/قطعی پرووایدر | کمی بعد دوباره تلاش کنید |
| «پاسخ در زمان مجاز نرسید» | مدل کند یا شبکه کند | مدل سبک‌تر یا شبکه را بررسی کنید |
| «این سرویس از موقعیت جغرافیایی شما در دسترس نیست» | محدودیت منطقه‌ای | VPN یا پرووایدر دیگری (مثل Ollama) را امتحان کنید |
| «این مدل تصویر را نمی‌پذیرد» | مدل بدون بینایی | پرووایدر/مدل دارای بینایی انتخاب کنید |
| «تابع ابری در این بیلد در دسترس نیست» | `functionsDeployed=false` یا تابع دیپلوی نشده | پرووایدر با کلید شخصی یا بیلد با `functionsDeployed=true` |
| خطای App Check در ورود/همگام‌سازی | enforcement روشن است ولی توکن دیباگ معتبر نیست | توکن را ثبت/چرخش دهید و بیلد را با `appCheckAppId`/`appCheckDebugToken` بسازید یا enforcement را موقتاً خاموش کنید |
| `API_KEY_SERVICE_BLOCKED` | کلید وب به بخشی از APIها محدود شده | Identity Toolkit، Token Service، Firestore، App Check، AI Logic و در صورت نیاز Cloud Functions را مجاز کنید |
| «بدون پیکربندی Firebase» | بیلد بدون config ساخته شده | `firebase.local.json` را بسازید و با `-RequireFirebase` دوباره build کنید |
