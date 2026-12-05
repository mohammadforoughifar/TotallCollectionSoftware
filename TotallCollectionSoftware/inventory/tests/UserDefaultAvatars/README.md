# تصویر پیش‌فرض مشترک کاربران

دامنهٔ تأییدشده: حساب‌های کاربری بدون عکس، در تنظیمات و فرم‌ها و تمام مصرف‌کنندگان عکس LoginUser/SystemUser؛ بدون قابلیت بارگذاریِ پیش‌فرضِ قابل‌تنظیم.

## تغییر تولیدی

- `Inventory.Shared/UserPhotoDefaults.cs` تنها منبع تصویر داخلی و قابل‌مشاهده است. API و مرورگر دقیقاً یک SVG امنِ ۱۲۸×۱۲۸ را مصرف می‌کنند؛ فایل seed یا `uploads/users/default.jpg` لازم نیست.
- `UserPhotoService.GetPhoto` عکس شخصی موجود را با همان بایت‌ها برمی‌گرداند. مسیر خالی، فایل گم‌شده یا صفر‌بایتی به تصویر مشترک می‌رسد، نه JPEG سفید یک‌پیکسلی. خواندنِ پیش‌فرض فایل یا رکوردی ایجاد نمی‌کند و فایل پیش‌فرض قدیمی نیز پاک/بازنویسی نمی‌شود.
- `UserAvatar` و بخش‌های عکس‌دار `SearchSelect`/`MultiSearchSelect` خطای بارگذاری، تصویر خراب و پاسخ یک‌پیکسلیِ API قدیمی را به همان تصویر داخلی برمی‌گردانند. نگهبانِ مقایسهٔ `src` از حلقهٔ بی‌پایان جلوگیری می‌کند؛ handlerها برای استفادهٔ مجدد Blazor از همان عنصر باقی می‌مانند.
- ساخت کاربر لاگین، ساخت کاربر سیستم و تعریف سریع کاربر در شناسنامهٔ سخت‌افزار، تصویر پیش‌فرض را نمایش می‌دهند. ویرایش، عکس ذخیره‌شدهٔ **همان حوزهٔ شناسه** را نشان می‌دهد؛ پیش‌نمایش انتخاب جدید اولویت دارد و انصراف، عکس ذخیره‌شده را برمی‌گرداند.
- آدرس پایهٔ API، اولویت `SystemUserId`، کلید `CacheBust`، پردازش JPEG با برش/تغییراندازهٔ ۳۰۰×۳۰۰ و محدودیت آپلود قبلی حفظ شده‌اند. مسیرهای کنترلر، مجوزها، امضا و داده‌های کاربران تغییر نکرده‌اند.
- موارد غیرکاربری در انتخاب‌گر عمومی عکس یا شناسهٔ ساختگی نمی‌گیرند. فایل عکسِ پروندهٔ مستقل پرسنلی HR به شناسهٔ Login/SystemUser نگاشت نشده و نمایش حروف اول آن ماژول بازطراحی نشده است.
- قاعدهٔ حذف عکسِ خودِ تنها امضاکننده در ردیف کارتابل، حذف قاب/فضای خالی و نمایش کامل افراد در جزئیات/گردش دست‌نخورده است. موضوع‌های عادی نمونه‌نامه‌ها حفظ شده‌اند.

## آزمون جدید

`UserDefaultAvatars.csproj` پروژهٔ کامل API/WASM را build نمی‌کند. فایل‌های واقعی `FileStore`، `UserPhotoService`، هر دو فایل کامل کنترلر و entityهای کاربر مستقیماً لینک شده‌اند. پایگاه SQLite محدود است؛ وابستگی‌های نامرتبط در `BackendFixture.cs` محدود/Fail-fast هستند. `UiProbe` فایل‌های واقعی Razor شامل هر سه فرم و کامپوننت‌های مشترک را کامپایل می‌کند.

- **۹۸ بررسی اجرایی:** تصویر یکسان و امن، نبود وابستگی به فایل پیش‌فرض، بایت‌های عکس واقعی، آپلود و جداسازی دو حوزهٔ شناسه، حفظ امضا، metadata مجوزِ عکس، فرم جدید/ویرایش/انتخاب/انصراف و CacheBust، انتخاب‌گرها.
- **۶۱ بررسی Chromium:** decode واقعی بایت‌های خروجی کنترلر در پاسخ HTTP ساختگی، 401/404/500، شبکهٔ قطع، تصویر خراب، 1×1 موفق با رویداد load، تغییر دوبارهٔ src روی همان DOM node، جلوگیری از retry بی‌پایان، نمونه‌های فرم و انتخاب‌گر، اندازه‌های ۳۲۰ تا ۱۴۴۰.
- تصاویر شخصی آزمون هم ساختگی‌اند. هیچ عکس واقعی کاربر، رمز یا توکنی در fixtureها نیست.

### اجرا

با SDK .NET 8 و Python/Playwright Chromium نصب‌شده، از ریشهٔ `inventory`:

```sh
dotnet restore tests/UserDefaultAvatars/UserDefaultAvatars.csproj --disable-parallel -p:NuGetAudit=false
dotnet build tests/UserDefaultAvatars/UserDefaultAvatars.csproj --no-restore -m:1 -p:UseSharedCompilation=false -p:RunAnalyzers=false
dotnet tests/UserDefaultAvatars/bin/Debug/net8.0/UserDefaultAvatars.dll /absolute/evidence/default-artifacts
python tests/UserDefaultAvatars/browser_check.py /absolute/evidence/default-artifacts
```

برای محیط کم‌حافظه: `DOTNET_PROCESSOR_COUNT=1`، `DOTNET_gcServer=0`، `DOTNET_GCHeapHardLimit=0x40000000` و `DOTNET_GCConserveMemory=9`؛ در build ثبت‌شده تحلیل nullable/analyzer خاموش بود.

`make_preview.py` با `beautifulsoup4` و خروجی مجموعهٔ `OutgoingSentRecipients`، پیش‌نمایش خودکفای سه‌تب را می‌سازد. تصویرهای نمونه محلی‌اند؛ کنترل‌های داخلی نمایش‌محور و غیرفعال‌اند، نه برنامهٔ منتشرشده.

## رگرسیون‌های اجراشده

| مجموعه | بررسی موفق |
|---|---:|
| OutgoingSentRecipients | 144 |
| InternalSentRecipients | 35 |
| LetterDetailsPerformance | 97 |
| InnerLetterAvatars | 45 |
| OutgoingLetterAvatars | 51 |
| IncomingLetterAvatars | 73 |
| UnifiedSecretariatAvatars | 64 |
| WorkOrderAvatars | 50 |
| UserCompanyPicker | 49 |
| RoleGroupSelection | 47 |
| مسیرهای ورود جزئیات | 6 |

جمع با ۹۸ بررسی جدید: **۷۵۹ بررسی متمرکز**؛ ۶۱ بررسی مرورگرِ جدید جداگانه است. مرورگرهای قبلی دوباره اجرا شدند: ۱۸۰ ردیف خود/سایر امضاکنندگان، ۱۰۸ ردیف گیرنده/امضاکننده، ۵۶ ردیف داخلی؛ فهرست کامل ۸ نفر در جزئیات در ۹ عرض. پیش‌نمایش نهایی در ۱۲ ترکیب تب/عرض، بدون شبکه، decode ناموفق یا overflow بررسی شد.

انتظارِ تست‌های قدیمی که URL فایل `default.jpg` را بررسی می‌کردند اکنون تصویر داخلی را بررسی می‌کند؛ دادهٔ base64 در خروجی HtmlRenderer پیش از مقایسه HTML-decode می‌شود. selector سه smoke-script قدیمی برای همین قرارداد اصلاح شد؛ آن سه سرور تعاملی CJS در این نوبت اجرا نشده‌اند.

## حدود اعتبارسنجی و انتشار

- این‌ها آزمون‌های متمرکز، SQLite، Razor/HtmlRenderer و مرورگر با پاسخ‌های ساختگی‌اند؛ اجرای SQL Server واقعی، HTTP واقعیِ محیط کاربر، middleware کامل مجوز، full publish یا deployment نیستند.
- هر ۱۱ پروژهٔ متمرکز بدون خطای build ساخته شد. یک هشدار موجود `CS1998` در `WorkOrders.razor` (خارج از تغییر) باقی ماند؛ ۱۰ پروژهٔ دیگر بدون هشدار بودند.
- ساختار موجودِ مودال مستقل تغییر عکس SystemUsers داخل شرط `ShowForm` است. فقط تصویر آن با فرم والدِ باز آزموده شد؛ دسترسی مستقل دکمهٔ فهرست اصلاح/تأیید نشده است.
- انتشار هماهنگ API و Client لازم است تا همهٔ حالت‌ها قرارداد تازه را داشته باشند. هیچ Migration، تغییر workflow، تغییر visitor/opening-balance یا full build در این اصلاح انجام نشده است.
