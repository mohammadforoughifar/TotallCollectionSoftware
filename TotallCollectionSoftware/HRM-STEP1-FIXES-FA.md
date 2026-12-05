# گزارش اجرای مرحلهٔ ۱ ارتقای ماژول «منابع انسانی پیشرفته (HRM)»

تاریخ: ۱۴۰۵/۰۹/۱۳

در این مرحله، ۴ دسته ایراد حیاتی امنیتی، منطقی و کارایی که در ممیزی کد کشف شده بود به‌صورت کامل برطرف شد:

---

## ۱) تقویم واقعی هجری شمسی و حذف کامل تاریخ‌های هاردکدشده (`1405/09/01`)

- **سرویس مرکزی جدید:** `Inventory.Api/Modules/Hrm/Services/HrmPersianCalendar.cs`
  - مبتنی بر `System.Globalization.PersianCalendar` رسمی .NET و منطقهٔ زمانی رسمی ایران (`Asia/Tehran` / `Iran Standard Time` با فال‌بک UTC+03:30 برای سازگاری کامل با لینوکس و ویندوز).
  - محاسبهٔ دقیق تعداد روزهای هر ماه (`DaysInMonth`: ۳۱، ۳۰، ۲۹ و اسفند کبیسهٔ ۳۰ روزه)، فاصلهٔ دقیق روزها (`DaysBetween`)، افزودن روز (`AddDays`)، و فاصلهٔ واقعی ماه‌ها (`MonthsBetweenSerials`).
- **حذف تاریخ‌های ثابت و تقویم تقریبی ۳۶۰ روزه در ۱۵ فایل:**
  - موتورها: `HrAnalyticsEngine`، `HrDashboardVisualEngine`، `HrSuccessionEngine`، `HrLaborEngine`، `HrReportEngine`، `HrSelfServiceEngine`، `HrTalentAiScorer`، `HrPayrollEngine`.
  - کنترلرها: `HrAnalyticsController`، `HrLaborController`، `HrRecruitmentController`، `HrSelfServiceController`، `HrTalentAiController`، `HrTrainingController`، `HrWelfareController`، `HrPayrollController`.
  - سیدر: `HrTalentAiSeeder`.

---

## ۲) اصلاحات حیاتی و بهینه‌سازی کارایی در موتور حقوق (`HrPayrollEngine` و `HrPayrollController`)

1. **کسر هم‌زمان تمام وام‌های جاری پرسنل:** پیش‌تر به دلیل استفاده از `FirstOrDefault`، اگر پرسنلی بیش از یک وام فعال داشت، فقط وام اول کسر می‌شد. اکنون تمامی وام‌های جاری هر پرسنل با ردیف شفاف مجزا در فیش حقوقی و ثبت ایدمپوتنت قسط (`Hrm_PAY_LoanInstallment`) کسر می‌شوند.
2. **محافظت از دوره‌های قفل‌شده در خود موتور:** وضعیت‌های `تأیید`، `تأییدشده`، `پرداخت‌شده` و `بسته` اکنون هم در کنترلر و هم در `HrPayrollEngine.CalculateAsync` قفل هستند و بدون `force: true` قابل بازنویسی نیستند.
3. **تاریخ پایان ماه واقعی:** به‌جای ثبت ثابت `/30` برای پایان هر ماه، تاریخ واقعی پایان ماه (`HrmPersianCalendar.MonthEndDate`) ثبت می‌شود.
4. **بهینه‌سازی شدید کارایی (حذف N×2 بار `SaveChangesAsync` درون حلقه):** کل محاسبهٔ دوره درون یک **تراکنش اتمیک دیتابیس (`BeginTransactionAsync`)** اجرا می‌شود و تعداد رفت‌وبرگشت‌های دیتابیس از `2N + 3` (مثلاً بیش از ۲۰۰۰ کوئری برای ۱۰۰۰ نفر) به **حداکثر ۳ ذخیرهٔ دسته‌ای** کاهش یافت.

---

## ۳) امن‌سازی کامل ورود دومرحله‌ای (OTP) در خودخدمتی کارکنان (`HrSelfServiceEngine` و `HrSelfServiceController`)

- **رفع حفرهٔ حیاتی «پذیرش هر عدد ۶ رقمی»:** پیش‌تر `Verify` فقط بررسی می‌کرد کد ۶ رقم باشد (`dto.Code.All(char.IsDigit)`) و هر ۶ رقمی قبول می‌شد!
- اکنون:
  - تولید OTP با `RandomNumberGenerator.GetInt32(100000, 1000000)` (امنیت رمزنگاری به‌جای `Random.Shared`).
  - تولید توکن نشست ۳۲ کاراکتری امن با `RandomNumberGenerator.GetBytes(16)`.
  - ذخیرهٔ صرفاً **هش SHA-256** کد OTP در حافظه با مهلت انقضای ۱۲۰ ثانیه (`IssueOtp`) و راستی‌آزمایی زمان‌ثابت (`CryptographicOperations.FixedTimeEquals`) و مصرف یک‌باره (`VerifyAndConsumeOtp`).
  - بررسی وضعیت قفل یا غیرفعال بودن حساب **پیش از** بررسی کد.
  - عدم افشای `demoCode` در محیط عملیاتی (`Production`) — فقط در `Development` برگردانده می‌شود.
  - اصلاح لینک‌های قدیمی `/hr-main/self-service` به `/hrm/self-service` در پاسخ و اعلان‌ها.

---

## ۴) بستن کامل شکاف مجوزهای نوشتنی (Write RBAC) در فازهای ۸ تا ۱۲

روی **۲۹ اندپوینت نوشتنی (`POST`)** در ۵ کنترلری که قبلاً هیچ چک مجوز نوشتنی نداشتند، نگهبان `DenyWriteAsync` متصل به ماژول مستقل `Hrm` اضافه شد:
- `HrLaborController` (۵ اندپوینت ← بخش `Labor`)
- `HrReportController` (۷ اندپوینت ← بخش `Reports`)
- `HrSelfServiceController` (۵ اندپوینت ← بخش `SelfService`)
- `HrMigrationController` (۵ اندپوینت ← بخش `Migration`)
- `HrTalentAiController` (۷ اندپوینت ← بخش `TalentAi`)
