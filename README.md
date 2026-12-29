# TypeFixer: تبدیل، ویرایش و استخراج سریع متن برای ویندوز

TypeFixer یک ابزار دوزبانه (فارسی/انگلیسی، RTL/LTR) روی **.NET 10 / WPF** است: اصلاح متن تایپ‌شده با چیدمان اشتباه صفحه‌کلید، معکوس‌سازی و تغییر بزرگی/کوچکی حروف، جستجو و ترجمهٔ وب، ساخت کد QR، ذخیره و درج متن‌های پرتکرار، خواندن متن با صدای ویندوز، **تبدیل دسته‌ای فایل‌ها**، **پشتیبان‌گیری رمزگذاری‌شده**، **OCR محلی با تشخیص خودکار زبان** (Tesseract + Windows OCR + استخراج اختیاری با AI)، **همگام‌سازی ابری اختیاری با رمزگذاری سرتاسری**، **دستیار هوش مصنوعی** (با حساب Google بدون کلید، Gemini، OpenAI و سازگارها، Ollama محلی) و **بررسی/به‌روزرسانی امن از GitHub Releases**.

> نام‌های تاریخی محصول: TypeFlow (۱.۰–۱.۳)، TypeFixer (۱.۴) و TypeFixer (از ۱.۵.۰). فضای نام‌های داخلی کد (`TypeFlow.*`)، نام فایل‌های پروژه و `AppId` نصب‌کننده برای سازگاری ارتقا حفظ شده‌اند.

وضعیت: **نسخهٔ ۱٫۱۰٫۱** با ۱۵۷ آزمون واحد/طلایی PASS: حذف پرووایدر داخلی OpenCode Go (کلید قدیمی آن در شروع پاک و انتخاب قبلی به Firebase/Gemini منتقل می‌شود)، حذف وضعیت تکراری نوار عنوان پنجرهٔ اصلی (فقط نوار وضعیت پایین می‌ماند) و باز شدن راهنما/درباره با اندازهٔ ثابت ۷۲۰×۵۸۰ بدون بزرگ‌شدن خودکار. تغییرات کامل: [`docs/changes-1.10.1.md`](docs/changes-1.10.1.md) · قبلی: [`docs/changes-1.10.0.md`](docs/changes-1.10.0.md)، [`docs/changes-1.9.3.md`](docs/changes-1.9.3.md) و نسخه‌های پیشین. جزئیات آزمون‌ها در [`docs/testing.md`](docs/testing.md).

> **تاریخچهٔ ۱.۱۰.۰:** ۱۵۸ آزمون واحد/طلایی PASS: **کاتالوگ پرووایدرها** (حذف Mistral AI و افزودن OpenCode Go با `https://opencode.ai/inference/go/openai/v1`، مدل `kimi-k3` و هدر `x-opencode-session`؛ به‌روزرسانی آدرس xAI به `https://api.grok.com/v1`)، **پرووایدر کاستوم** (پاپ‌آپ شبیه تغییر عبارت عبور با نام، Base URL، کلید اختیاری و مدل؛ حداکثر ۲۰ مورد؛ ذخیره با DPAPI؛ فقط OpenAI-compatible و HTTPS یا http برای loopback)، **حذف پرووایدر** کنار «پاک‌کردن کلید» (پاک‌کردن کلید/مدل، مخفی‌کردن داخلی با بازگردانی از کمبو یا حذف دائمی کاستوم) و **اصلاح اتصال/خطاهای BYOK** (ConnectTimeout ده‌ثانیه‌ای، دورزدن پروکسی برای loopback، timeout پانزده‌ثانیه‌ای فهرست مدل‌ها، بارگذاری موازی، نگاشت ۴۰۲/سهمیه/اعتبار/اشتراک با پیام واقعی، الگوهای کامل‌تر مدل ناموجود، retry برای `role: system` و `image_url` رشته‌ای). تغییرات کامل: [`docs/changes-1.10.0.md`](docs/changes-1.10.0.md) · قبلی: [`docs/changes-1.9.3.md`](docs/changes-1.9.3.md)، [`docs/changes-1.9.2.md`](docs/changes-1.9.2.md)، [`docs/changes-1.9.1.md`](docs/changes-1.9.1.md)، [`docs/changes-1.9.0.md`](docs/changes-1.9.0.md) و [`docs/changes-1.8.0.md`](docs/changes-1.8.0.md). جزئیات آزمون‌ها در [`docs/testing.md`](docs/testing.md).

> **تاریخچهٔ ۱.۹.۳:** با ۱۴۷ آزمون واحد/طلایی PASS و اصلاح دو حوزه: **BYOK** (نمایش پیام واقعی پرووایدر به‌جای خطای گمراه‌کنندهٔ «حداکثر ۸۰۰۰ نویسه»، خواندن شکل‌های خطای Mistral/Groq/۴۲۲، قالب تصویر رشته‌ای Mistral، به‌روزرسانی پیش‌فرض‌های Groq/Mistral/xAI، جایگزینی خودکار مدل ناموجود/decommissioned در هنگام اجرا و ذخیرهٔ آن) و **متن‌های بلند** (تکه‌تکه‌سازی خودکار تا ۱۰۰٬۰۰۰ نویسه با حفظ مرز پاراگراف/جمله، شکست خودکار تکه در خطای طول، نقشه‌reduce برای خلاصه‌سازی و نمایش پیشرفت بخش‌ها)، به‌همراه **لوگوی تازه** (اعمال موکاپ ۰۹ «Text Cursor»: سه خط متن و نشانگر تایپ کهربایی، آیکون کاشی تیره). اصلاحات ۱٫۹٫۲ (تایم‌اوت جداگانه تا ۱۸۰ ثانیه و خاموش‌کردن thinking در Ollama، `PickDefault` و حذف بخش‌های `thought` در Gemini، OCR متن روشن روی زمینهٔ روشن با CER واقع‌گرایانه ۰٫۰۳۹ و ۲۸/۲۸ قدیمی با ۰٫۰۰۴۴، جابه‌جایی دکمهٔ «استخراج با AI» کنار «استخراج متن» و لوگوی ۱٫۹٫۲) و بازبینی سه‌دوره‌ای ۱.۹.۱ و AI با حساب Google (پرووایدر `firebase` روی Firebase AI Logic با App Check debug token) به قوت خود باقی است. گزارش ۱.۹.۱: [`docs/audit-1.9.1.md`](docs/audit-1.9.1.md) · تغییرات: [`docs/changes-1.9.3.md`](docs/changes-1.9.3.md) · قبلی: [`docs/changes-1.9.2.md`](docs/changes-1.9.2.md)، [`docs/changes-1.9.1.md`](docs/changes-1.9.1.md)، [`docs/changes-1.9.0.md`](docs/changes-1.9.0.md) و [`docs/changes-1.8.0.md`](docs/changes-1.8.0.md). بنچمارک OCR ۱.۹.۰ (مبنای مقایسه): CER ۰٫۰۸۵۴ (WER ۰٫۲۵۹۳، زبان ۲۱/۲۲، پاک ۱۶/۲۲) و CER ۰٫۰۰۶۵ روی ۲۸ تصویر قدیمی؛ جزئیات در [`docs/testing.md`](docs/testing.md) و بخش [«حالت پ»](docs/firebase.md).

## بسته‌های آماده

بسته‌های نسخهٔ **۱.۱۰.۱** در [GitHub Releases](https://github.com/PhoenixDev/TypeFixer/releases/latest) بارگذاری می‌شوند و همین فایل‌ها در `dist/` نسخهٔ ZIP کامل نیز هستند. `dist/` به‌دلیل محدودیت ۱۰۰MB در Git معمولی ردیابی نمی‌شود.

| بسته | مسیر در ZIP کامل | اندازه (بایت) | SHA-256 |
|---|---|---:|---|
| نصب‌کننده (Inno Setup، تک‌کاربره، بدون نیاز به ادمین) | `dist/installer/TypeFixer-1.10.1-win64-setup.exe` | ۱۵۹٬۰۲۵٬۸۸۹ | `964e410ef75e1598918a15763f913ed2374ced5c1f6a7fc1d23a8e2c97728960` |
| نسخهٔ پرتابل (تک‌فایل، self-contained) | `dist/portable/TypeFixer-1.10.1-win64-portable.zip` | ۱۶۳٬۵۷۰٬۰۷۹ | `96fb19e04869fa93f556c95eecc66cea9313e4b18001a21994602ba3e12046c7` |
| مانیفست به‌روزرسانی (امضاشده) | `dist/update.json` | ۵۶۲ | `b545b5452da195263fec23bb672113ee75b36113d00bc99ebaf918d3cd6b5776` |

فهرست کامل هش‌ها: `dist/SHA256SUMS.txt` (در ZIP کامل) · وضعیت امضا/مانیفست: `dist/SIGNING.txt` (امضای مانیفست `VALID`، بسته‌ها بدون Authenticode) · شواهد نگه‌داری‌شده: [`docs/evidence/1.10.1/`](docs/evidence/1.10.1/). نسخه‌های قدیمی‌تر در Git یا ZIP کامل نیستند؛ برای بازتولید آن‌ها باید از تاریخچه/Releses استفاده شود.

> **پیکربندی Firebase:** این بسته‌ها با پیکربندی پروژهٔ واقعی `typefixer-7fe554` (پلن Spark، Firestore در `us-central1`، `functionsDeployed=false`) ساخته شده‌اند؛ ورود Google، همگام‌سازی سرتاسری، **AI با حساب Google (Firebase AI Logic؛ پس از یک‌بار «Get started» در کنسول و با App Check debug token جاسازی‌شده در بیلد)** و AI با کلید شخصی (Gemini، OpenAI و سازگارها، Ollama محلی و پرووایدر کاستوم) در دسترس‌اند. تابع ابری AI در پلن Spark قابل دیپلوی نیست؛ پس از فعال‌کردن Blaze طبق [`docs/firebase.md`](docs/firebase.md) دیپلوی و با پرچم `functionsDeployed` در بیلد فعال می‌شود. صفحهٔ معرفی و حریم خصوصی: [`https://typefixer-7fe554.web.app/`](https://typefixer-7fe554.web.app/) و [`privacy.html`](https://typefixer-7fe554.web.app/privacy.html). بیلد بدون پیکربندی هم پشتیبانی می‌شود و همهٔ ابزارهای محلی را کامل دارد.

> **وضعیت امضا:** بسته‌های محلی `dist/` بدون امضای Authenticode هستند (گواهی تجاری هنوز تهیه نشده)، اما `update.json` با کلید RSA پروژه امضا و تأیید شده است. برای امضای trusted و برطرف‌شدن هشدار SmartScreen طبق [`docs/signing.md`](docs/signing.md) گواهی معتبر تنظیم کنید.

## قابلیت‌ها

- **تبدیل چیدمان (F10)، معکوس‌سازی (F6)، بزرگی/کوچکی (Shift+F10)، جستجو (Ctrl+G)، ترجمهٔ وب (Ctrl+T)، کد QR (Ctrl+M)، متن‌ها (Alt+C / Alt+V)، ناحیهٔ صفحه OCR (Ctrl+Alt+O)، TTS (Ctrl+Q)، ماشه‌های ماوس/دست‌زدن، نوار نشانگرها و نشانگر زبان.**
- **تبدیل دسته‌ای فایل‌ها:** چند فایل/پوشه، تبدیل چیدمان/معکوس/کیس، کدگذاری خودکار یا دستی، حفظ زمان‌بندی SRT/VTT، خروجی در پوشهٔ جدید و بازنویسی فقط با تأیید.
- **پشتیبان‌گیری و بازیابی رمزگذاری‌شده (دستی):** فایل `.tfbak` با AES-256-GCM + PBKDF2 یا DPAPI؛ پشتیبان‌های قدیمی `.lnbak`/`.tfbak` (TypeFlow) نیز پذیرفته می‌شوند.
- **OCR محلی با تشخیص خودکار قوی‌تر (۱.۸.۰):** Tesseract 5.2.0 با ۹ مدل `tessdata_best` و Windows OCR در صورت نصب بستهٔ زبان ویندوز؛ مقیاس‌گذاری بر پایهٔ ارتفاع متن، شبکهٔ پس‌زمینهٔ وابسته به اندازهٔ خط، تصمیم قطبیت بر پایهٔ جوهرِ متفاوت با پس‌زمینه، واریانت‌های `normalized`/`binary`/`inverted`/`polarnorm` (پنل‌های تیره داخل صفحهٔ روشن) و `chroma` (متن رنگی هم‌روشنایی)، ترتیب خواندن دوبعدی `OcrReadingOrder` برای ستون‌ها/جدول، بازخوانی خطوط ترکیبی در سطح دنباله‌های هم‌خط، کاوش زبان که فقط زبان اضافه می‌کند (صفحهٔ عربی‌خط همیشه `fa+en`)، نرمال‌سازی فارسی (`ي→ی`، `ك→ک`، حذف اعراب) و دکمه‌های اختیاری «استخراج/اصلاح/ترجمه با AI» با هشدار نتیجهٔ کم‌کیفیت؛ میانبر **Ctrl+Alt+O**. میانگین CER واقع‌گرایانه ۰٫۲۰۷ → **۰٫۰۸۵**؛ جزئیات و اعداد در [`docs/ocr.md`](docs/ocr.md).
- **حساب Google و همگام‌سازی ابری (اختیاری):** ورود فقط با Google از طریق مرورگر سیستم (OAuth loopback + PKCE)، همگام‌سازی تنظیمات قابل‌حمل و متن‌ها با **رمزگذاری سرتاسری** (PBKDF2-SHA256 ۶۰۰٬۰۰۰ تکرار + AES-256-GCM؛ Firebase فقط دادهٔ رمزشده را می‌بیند)، ادغام سه‌طرفه با وضعیت مبنا، **عبارت عبور فقط یک‌بار در دیالوگ** و ذخیرهٔ فوری کلید مشتق‌شده، **مسیر «جای‌گذاری دادهٔ ابری» برای دادهٔ ناخوانا** (`ReplaceRemote`)، تغییر عبارت عبور، همگام‌سازی خودکار/دستی و پشتیبانی از حجم‌های بزرگ با chunk. نشست و کلیدها با DPAPI روی دستگاه می‌مانند.
- **دستیار هوش مصنوعی (اختیاری):** پنجرهٔ `AiWindow` با ترجمه (جهت خودکار فارسی↔انگلیسی)، اصلاح متن OCR، بازنویسی (روان/رسمی/مختصر) و خلاصه‌سازی؛ دکمه‌های «اصلاح با AI»، «ترجمه با AI» و «استخراج با AI» در OCR با «واگرد» (با هشدار وقتی اطمینان خروجی محلی زیر ۷۰ است)؛ دکمهٔ `AI` کنار جعبهٔ ترجمه. **AI با حساب Google (۱.۸.۰، زنده آزموده‌شده):** پرووایدر `firebase` روی Firebase AI Logic (backend رسمی Gemini Developer API، سهمیهٔ رایگان روی پلن Spark، بدون کلید و بدون کارت بانکی) که با ورود Google فعال می‌شود و در بیلد پیکربندی‌شده پیش‌فرض است؛ از «Get started» در کنسول، App Check برای AI Logic اجباری است و بیلد توکن دیباگ ثبت‌شدهٔ اپ وب را با `exchangeDebugToken` به توکن کوتاه‌عمر App Check تبدیل و در `X-Firebase-AppCheck` می‌فرستد (راهنمای چرخش توکن در `docs/firebase.md`). پرووایدرهای کلید شخصی داخلی با **آدرس‌های پایهٔ ثابت**: Google Gemini، OpenAI، Groq، DeepSeek، OpenRouter، xAI، Ollama محلی و **پرووایدر کاستوم** (OpenAI-compatible؛ نام، Base URL، کلید اختیاری و مدل؛ حداکثر ۲۰ مورد)؛ **کلید جدا برای هر پرووایدر** (`ai-key-<id>.bin` با DPAPI؛ Ollama بدون کلید) و «آزمایش کلید». **فهرست مدل‌های خودکار (۱.۹.۰):** برای این هفت پرووایدر داخلی، فهرست مدل‌های موجود از `GET /models` خود پرووایدر خوانده می‌شود و کاربر فقط از کمبوی «مدل» انتخاب می‌کند (بارگذاری خودکار هنگام باز شدن پنجره، تغییر پرووایدر، ذخیرهٔ کلید و پس از آزمایش موفق؛ دکمهٔ بازخوانی برای `ollama pull` یا خطای موقت). انتخاب هر پرووایدر جداگانه در `AiModels` (`settings.json`، دستگاه‌محلی مثل کلیدها) ذخیره می‌شود و با جابه‌جایی برمی‌گردد. «تابع ابری Firebase» فقط وقتی پرچم `functionsDeployed` در بیلد روشن باشد نمایش داده می‌شود. هیچ درخواستی بدون تیک رضایت (نسخهٔ ۲: متن و تصویر) و کلیک کاربر ارسال نمی‌شود. **اصلاحات ۱.۹.۳:** پیام واقعی پرووایدر در خطاها نمایش داده می‌شود (به‌جای پیام گمراه‌کنندهٔ ۸۰۰۰ نویسه)؛ مدل ناموجود/decommissioned خودکار از فهرست همان پرووایدر جایگزین و ذخیره می‌شود؛ متن‌های بلندتر از ۸۰۰۰ نویسه خودکار تکه‌تکه می‌شوند (تا ۱۰۰٬۰۰۰ نویسه) و در خطای طول، تکه‌ها دوباره نصف می‌شوند؛ بخش تصویر Mistral به‌صورت رشتهٔ data URL فرستاده می‌شود و پیش‌فرض‌های Groq (`qwen/qwen3.8-27b`)، Mistral (`ministral-3-8b-25-12`) و xAI (`grok-4.7`) به‌روز شده‌اند. **به‌روزرسانی ۱.۱۰.۱:** پرووایدر OpenCode Go از فهرست داخلی حذف شد (کلید قدیمی آن در شروع پاک و انتخاب قبلی به Firebase/Gemini منتقل می‌شود)؛ فهرست جاری همان هفت پرووایدر بالا به‌همراه پرووایدر کاستوم است. **تاریخچهٔ ۱.۱۰.۰:** Mistral AI حذف و OpenCode Go (`https://opencode.ai/inference/go/openai/v1`، `kimi-k3`، هدر `x-opencode-session`) و xAI (`https://api.grok.com/v1`) اضافه/به‌روز شدند؛ پرووایدر کاستوم با پاپ‌آپ و کلید DPAPI اضافه شد؛ «حذف پرووایدر» کنار «پاک‌کردن کلید» با بازگردانی پرووایدرهای داخلی فعال شد؛ `ConnectTimeout` ده‌ثانیه‌ای و دورزدن پروکسی loopback، timeout پانزده‌ثانیه‌ای فهرست مدل‌ها و بارگذاری موازی، نگاشت ۴۰۲/سهمیه/اشتراک و retryهای `role: system`/`image_url` رشته‌ای اضافه شدند.
- **اعلان‌ها و دیالوگ‌های تازه (۱.۷.۰):** نوار وضعیت رنگی پایین همهٔ پنجره‌ها (خنثی/اطلاعات/موفق/هشدار/خطا با آیکون و انیمیشن کوتاه)، اعلان کوچک بالای سینی برای نتیجهٔ میان‌برهای سراسری، و دیالوگ‌های `AppDialog` با پس‌زمینهٔ کم‌رنگ، نشان آیکون، فیلدهای رمز/متن و دکمهٔ امن در اقدام‌های خطرناک؛ ورودی‌ها و فیلدهای رمز بازطراحی شدند (رمز همیشه LTR).
- **به‌روزرسانی امن:** مانیفست امضاشده RSA-PSS، SHA-256 و بررسی Authenticode، مخزن ثابت زمان ساخت `PhoenixDev/TypeFixer`.
- **دو تم قابل انتخاب با اعمال فوری:** «شب کهربایی» (تیره، پیش‌فرض) و «کاغذ و مرکب» (روشن).
- **اندازهٔ خودکار پنجره‌ها:** پنجره‌ها بر اساس محتوا تا سقف فضای کاری باز می‌شوند (اصلی ۱۱۸۰×۹۵۹، OCR ۹۰۰×۸۶۳، AI ۸۶۰×۹۰۳، حساب/همگام‌سازی ۸۶۰×۹۴۰ فارسی و ۸۶۰×۹۵۸ انگلیسی روی فضای کاری ۱۹۲۰×۱۰۳۲؛ ارتفاع حساب در ۱.۹.۱ یک خط (~۱۹px) بزرگ‌تر شد تا متن رضایت AI کامل و چندخطی دیده شود)؛ **تنظیمات ۶ تب** دارد (۹۰۰×۷۱۸ بدون اسکرول) و تبدیل دسته‌ای ۹۰۰×۹۱۹، پشتیبان‌گیری ۷۶۰×۶۳۷.
- **لوگوی تازه (از ۱.۹.۳، موکاپ ۰۹ «Text Cursor»):** سه خط متن گرد با مرکب و نشانگر تایپ کهربایی، به‌همراه وردمارک «Type»+«Fixer» در نوار عنوان و اسپلش و آیکون هفت‌فریمی با کاشی تیره (سه‌خط کرم و نشانگر کهربایی)؛ موکاپ‌های ۱۰ کانسپت در `mockups/logo-1.9.2/`؛ پرتابل/نصبی با مهاجرت از TypeFixer/TypeFlow، سینی سیستم، تک‌نمونه، راهنما/دربارهٔ جامع.

## حریم خصوصی (خلاصه)

تبدیل‌ها، OCR، TTS، پشتیبان‌گیری، تبدیل دسته‌ای و ابزارهای محلی کاملاً روی دستگاه اجرا می‌شوند و برنامه تلمتری ندارد. ارتباط شبکه‌ای فقط با اقدام شما انجام می‌شود: باز کردن مرورگر برای جستجو/ترجمه، بررسی به‌روزرسانی GitHub، و در صورت فعال‌سازی صریح: ورود Google، همگام‌سازی رمزگذاری‌شده با Firebase، و ارسال متن انتخاب‌شده (و در «استخراج با AI» تصویر کوچک‌شده) به پرووایدر AI انتخابی، آن هم با رضایت و دکمهٔ اجرا؛ در حالت «AI با حساب Google» درخواست با توکن ID حساب شما به `firebasevertexai.googleapis.com` می‌رود. آدرس‌های پایهٔ پرووایدرهای داخلی ثابت‌اند؛ پرووایدر کاستوم فقط به Base URL امنی که خودتان وارد می‌کنید (HTTPS، یا http فقط برای loopback) وصل می‌شود. جزئیات در [`docs/firebase.md`](docs/firebase.md) و [`docs/limitations.md`](docs/limitations.md).

## میانبرهای پیش‌فرض

| عملیات | میانبر | کد |
|---|---|---|
| تبدیل چیدمان | `F10` | 121 |
| معکوس‌سازی | `F6` | 117 |
| بزرگی/کوچکی | `Shift+F10` | 65657 |
| جستجوی وب | `Ctrl+G` | 131143 |
| ترجمهٔ وب | `Ctrl+T` | 131156 |
| کد QR | `Ctrl+M` | 131149 |
| ذخیرهٔ متن | `Alt+C` | 262211 |
| فهرست متن‌ها | `Alt+V` | 262230 |
| OCR ناحیهٔ صفحه | `Ctrl+Alt+O` | 393295 |
| خواندن متن (خاموش) | `Ctrl+Q` | 131153 |

## ساخت و آزمون

```powershell
# ساخت برنامه
dotnet build TypeFlow.slnx -c Release

# آزمون‌ها (۱۵۷ آزمون)
dotnet test tests/TypeFlow.Tests/TypeFlow.Tests.csproj -c Release

# رندر یک نما با تم مشخص
src\TypeFlow.App\bin\Release\net10.0-windows10.0.19041.0\TypeFixer.exe --render out.png --view main --theme paper-ink

# آزمون موتور OCR
src\TypeFlow.App\bin\Release\net10.0-windows10.0.19041.0\TypeFixer.exe --ocr-test image.png --ocr-lang fa+en --ocr-auto --ocr-out result.txt --data data-dir

# ساخت کامل بدون امضا؛ برای فعال‌سازی قابلیت‌های ابری packaging/firebase.local.json را طبق docs/firebase.md بسازید
powershell -NoProfile -ExecutionPolicy Bypass -File packaging/build.ps1 -SignMode none

# ساخت با مانیفست امضاشده (کلید خصوصی محلی، خارج از مخزن)
powershell -NoProfile -ExecutionPolicy Bypass -File packaging/build.ps1 -SignMode none -RequireUpdateSignature -UpdateSignKeyFile C:\path\to\update-key.txt

# ساخت با فایل پیکربندی Firebase در مسیر دیگر
powershell -NoProfile -ExecutionPolicy Bypass -File packaging/build.ps1 -SignMode none -FirebaseConfig path\to\firebase.local.json
```

پیش‌نیاز نصب‌کننده: Inno Setup 6. برای راه‌اندازی Firebase/Gemini: [`docs/firebase.md`](docs/firebase.md)؛ آزمون‌ها: [`docs/testing.md`](docs/testing.md)؛ OCR: [`docs/ocr.md`](docs/ocr.md)؛ به‌روزرسانی: [`docs/updates.md`](docs/updates.md) و [`docs/signing.md`](docs/signing.md)؛ بازسازی از صفر: [`docs/rebuild-from-zero.md`](docs/rebuild-from-zero.md).

## ساختار پروژه

```
TypeFixer 1.10.1/
├─ .github/workflows/             CI و Release (Release خودکار با tag پشت متغیر RELEASE_AUTOMATION_ENABLED)
├─ firebase/                      firestore.rules، firebase.json، hosting/ (صفحات معرفی/حریم خصوصی)، Cloud Function typefixerAi (Node 20)
├─ mockups/                       موکاپ‌ها، ۱۰ گزینهٔ تم (theme-options/) و ۱۰ کانسپت لوگوی ۱.۹.۲ (logo-1.9.2/)
├─ TypeFlow.slnx
├─ src/TypeFlow.Core/              موتور تبدیل، جدول‌ها، QR، Claps، Batch، Backup، Update، OCR، WindowFit، Firebase/ (Auth، Firestore، Sync، AI)
├─ src/TypeFlow.App/               اپ WPF (پنجره‌ها، CloudWindow/AiWindow، سرویس‌ها، Tesseract، Windows OCR، تم‌ها، منابع)
├─ tests/TypeFlow.Tests/           آزمون‌های xUnit + fixtureهای طلایی (۱۵۷ آزمون)
├─ packaging/                      اسکریپت ساخت، Inno Setup (TypeFixer.iss)، make-icon.py، firebase.example.json، امضا، UpdateSigner، README بسته‌ها
├─ assets/                         فونت‌ها، صداها، آیکون TypeFixer.ico، نقشه‌ها و مدل‌ها/کتابخانه‌های OCR
├─ dist/                           بسته‌های نهایی ۱.۱۰.۱، update.json(.sig) و SHA256SUMS؛ فقط در ZIP کامل/Release، نه در Git
├─ previews/                       پیش‌نمایش‌های واقعی (و themes/ برای دو تم؛ شامل cloud، ai، dialog و dialoginput)
├─ docs/                           معماری، طراحی، آزمون، OCR، Firebase، به‌روزرسانی، امضا، شواهد ۱.۱۰.۱، راهنمای بازسازی و مستندات RE
├─ LICENSE                         مجوز MIT برای کد اصلی
├─ SECURITY.md                     سیاست گزارش امنیتی
└─ README.md / THIRD-PARTY-NOTICES.txt
```

تاریخچهٔ ویژگی‌های هر نسخه در `docs/changes-*.md` است؛ `docs/re/` شواهد پژوهشی تاریخی است و برای ساخت برنامه لازم نیست. خروجی‌های تولیدی (`bin/`، `obj/`، `work/`، `graphify-out/`) در مخزن نیستند.

## منابع و مجوز

- کد اصلی این مخزن تحت مجوز **MIT** منتشر می‌شود ([`LICENSE`](LICENSE))؛ اجزای شخص ثالث تابع مجوز خودشان‌اند.
- فونت‌های Vazirmatn و Lalezar با مجوز SIL OFL همراه برنامه هستند.
- OCR از Tesseract 5 (Apache-2.0)، Leptonica (BSD-2)، مدل‌های `tessdata_best` و `osd` (Apache-2.0) و کتابخانه‌های رانتایم VC++ (app-local) استفاده می‌کند؛ Windows OCR بخشی از سیستم‌عامل ویندوز است.
- Firebase و پرووایدرهای AI (Gemini، OpenAI و سازگارها، Ollama محلی) سرویس‌های میزبانی‌شده/محلی هستند و فقط در صورت پیکربندی/فعال‌سازی و اجرای کاربر استفاده می‌شوند؛ هیچ SDK فایربیس/Gemini در بستهٔ برنامه نیست و پروتکل‌ها مستقیم با HTTPS/WinRT پیاده شده‌اند. جزئیات در [`THIRD-PARTY-NOTICES.txt`](THIRD-PARTY-NOTICES.txt).
- مستندات `docs/re/` صرفاً شواهد پژوهشی مهندسی معکوس هستند و در برنامه یا بسته‌های خروجی استفاده نمی‌شوند؛ برای ساخت برنامه لازم نیستند.
- گزارش امنیتی: [`SECURITY.md`](SECURITY.md) (از GitHub Security Advisories استفاده کنید؛ کلید یا دادهٔ حساس در Issue نگذارید).

## مستندات

- [فهرست مستندات](docs/README.md)
- [بازسازی از صفر](docs/rebuild-from-zero.md)
- [شواهد تأیید ۱.۱۰.۱](docs/evidence/1.10.1/)
- [تغییرات نسخهٔ ۱.۱۰.۱ (حذف OpenCode Go، حذف وضعیت تکراری بالا و اندازهٔ ثابت راهنما/درباره)](docs/changes-1.10.1.md)
- [تغییرات نسخهٔ ۱.۱۰.۰ (OpenCode Go، پرووایدر کاستوم، حذف/بازگردانی پرووایدر و اصلاح اتصال BYOK)](docs/changes-1.10.0.md)
- [تغییرات نسخهٔ ۱.۹.۳ (رفع خطای گمراه‌کنندهٔ BYOK با Groq/Mistral، تکه‌تکه‌سازی خودکار متن‌های بلند، لوگوی موکاپ ۰۹)](docs/changes-1.9.3.md)
- [تغییرات نسخهٔ ۱.۹.۲ (رفع BYOK، OCR متن روشن روی زمینهٔ روشن، جابه‌جایی دکمهٔ AI، لوگوی تازه)](docs/changes-1.9.2.md)
- [بازبینی جامع ۱.۹٫۱ (سه دور: UI/UX، کد/امنیت، عملکرد)](docs/audit-1.9.1.md)
- [تغییرات نسخهٔ ۱.۹.۱ (رفع ایرادهای بازبینی، دسترس‌پذیری، امنیت، پایداری)](docs/changes-1.9.1.md)
- [تغییرات نسخهٔ ۱.۹.۰ (بارگذاری خودکار فهرست مدل‌های هر پرووایدر BYOK و ذخیرهٔ جداگانه)](docs/changes-1.9.0.md)
- [تغییرات نسخهٔ ۱.۸.۰ (OCR واقع‌گرایانه، AI با حساب Google، ترجمهٔ AI در صفحهٔ OCR)](docs/changes-1.8.0.md)
- [تغییرات نسخهٔ ۱.۷.۰ (رفع هشت ایراد، OCR، AI چندپرووایدری، اعلان‌ها)](docs/changes-1.7.0.md)
- [تغییرات نسخهٔ ۱.۶.۰ (همگام‌سازی ابری و AI)](docs/changes-1.6.0.md)
- [راه‌اندازی Firebase و پرووایدرهای AI](docs/firebase.md)
- [OCR محلی دو موتوره](docs/ocr.md)
- [به‌روزرسانی امن از GitHub](docs/updates.md)
- [امضای کد و انتشار در GitHub](docs/signing.md)
- [معماری بازسازی](docs/architecture.md)
- [طراحی رابط](docs/ux-design.md)
- [ساخت و انتشار](docs/build-and-release.md)
- [آزمون و تأیید](docs/testing.md)
- [محدودیت‌ها و ملاحظات امنیتی](docs/limitations.md)
- [۱۰ پیشنهاد توسعه و تقویت](docs/feature-proposals.md)
