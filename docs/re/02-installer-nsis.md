# نصب‌کنندهٔ اصلی (NSIS) و رفتار نصب

## ۱. ساختار نصب‌کننده

- نصاب با **NSIS 2.51** ساخته شده است (مانیفست: `Nullsoft Install System v2.51`، `requestedExecutionLevel = requireAdministrator`).
- دیالوگ‌ها و صفحه‌های ویزارد از قالب Modern UI 2 (`modern-wizard.bmp`، `modern-header.bmp`) و پلاگین‌های `nsDialogs.dll` و `System.dll` استفاده می‌کنند.
- اسکریپت `[NSIS].nsi` توسط 7-Zip 18.05 استخراج نشد؛ بنابراین جزئیات نصب از سه منبع بازسازی شده‌اند: فایل‌های داخل بسته، مانیفست و داده‌های نصب‌شدهٔ موجود روی این سیستم.

## ۲. شواهد نصب واقعی روی سیستم

هنگام تحلیل، نسخهٔ نصب‌شده و در حال اجرای برنامه در مسیر زیر مشاهده شد (بدون اجرای مجدد نصاب یا دست‌زدن به آن):

- مسیر نصب: `C:\Program Files (x86)\TypeFixer\`
- فایل‌های نصب‌شده دقیقاً همان ۸ فایل/پوشهٔ Extract شده هستند: `AutoRun.exe`، `TypeFixer.exe`، `TypeFixer.exe.config`، `TypeFixerSDK.dll`، `ReadMe.txt`، `ThoughtWorks.QRCode.dll`، `Uninstall.exe` و `he-IL\TypeFixer.resources.dll`.
- ورودی حذف در رجیستری:
  - کلید: `HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\TypeFixer 5.8.2`
  - `DisplayName = TypeFixer 5.8.2`، `DisplayVersion = 5.0`، `Publisher = TypeFixer.com`، `UninstallString = C:\Program Files (x86)\TypeFixer\Uninstall.exe`.
- کلید اجرای خودکار: `HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run` با نام `TypeFixer` و مقدار `C:\Program Files (x86)\TypeFixer\TypeFixer.exe`.
- فرایند در حال اجرا: `C:\Program Files (x86)\TypeFixer\TypeFixer.exe` (تاریخ شروع در گزارش `work/notes/`). تنها پنجرهٔ قابل مشاهدهٔ آن یک کنترل مخفی `Internet Explorer_Hidden` بود (برنامه سینی‌محور است).
- در پوشه‌های Start Menu و Desktop این کاربر میانبر TypeFixer یافت نشد؛ ممکن است حذف شده باشد یا نصاب میانبری نساخته باشد. این مورد با قطعیت اثبات نشد.

> نتیجه: نصاب به‌صورت پیش‌فرض per-machine است و در `Program Files (x86)` نصب می‌کند؛ حذف‌کننده (Uninstall.exe) هم NSIS است و کلید Uninstall را حذف می‌کند.

## ۳. اجرای خودکار (`AutoRun.exe`)

دیکامپایل `AutoRun.exe` نشان داد:

- آرگومان‌ها: `runAtStartUp` (نوشتن مقدار `TypeFixer` در `HKLM\...\Run` با مسیر `Application.StartupPath\TypeFixer.exe`)، `deletRunAtStartUp` (حذف مقدار)، `checkIfAdministrator` (خروجی ۱۰ برای ادمین، ۱− برای غیر ادمین)، `beforeinstall` (کشتن نمونهٔ در حال اجرا).
- بدون آرگومان: پیام وضعیت اجرای خودکار را نشان می‌دهد.
- برنامهٔ اصلی (`FrmMain`) در نخستین اجرا و هنگام پرسش «Run at Windows startup?» این ابزار را صدا می‌زند؛ چون نوشتن در HKLM نیازمند ادمین است، درخواست UAC از طریق همین بررسی مدیریت می‌شود.

## ۴. حذف (Uninstall)

- `Uninstall.exe` یک نصاب NSIS است که معمولاً فایل‌های نصب، میانبرها و کلید Uninstall را حذف می‌کند.
- برنامهٔ اصلی با آرگومان `uninstall` صفحهٔ `http://www.TypeFixer.com/Uninstall.html` را باز می‌کند و فرایند خود را می‌کشد؛ این نشانی امروز در دسترس نیست.

## ۵. تفاوت نصب‌کنندهٔ بازسازی‌شده

بستهٔ جدید با **Inno Setup 6.7.3** ساخته می‌شود و آگاهانه per-user است تا نیازی به UAC/ادمین نداشته باشد:

- مسیر پیش‌فرض: `%LOCALAPPDATA%\Programs\TypeFlow`
- کلید Uninstall در `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\{8E3B0D4F-2C6A-4D9B-9F5E-6A1B7C2D8E4F}_is1`
- میانبر Start Menu برای کاربر فعلی؛ میانبر Desktop اختیاری (پیش‌فرض خاموش)
- حذف مقدار اجرای خودکار `TypeFlow` از `HKCU\...\Run` هنگام Uninstall
- دادهٔ کاربر در `%LOCALAPPDATA%\TypeFlow` هنگام حذف پاک نمی‌شود

جزئیات در `docs/build-and-release.md`.
