# مستندات توسعهٔ سازمانی فاز ۸ منابع انسانی — روابط کار، انضباطی، کمیته و تسویه‌حساب پایان خدمت

## خلاصه اجرایی
فاز ۸ ماژول «منابع انسانی پیشرفته (HRM)» (`Hrm_IRC_*`) به استاندارد کامل **روابط کار، کمیته انضباطی و تسویه‌حساب قانون کار جمهوری اسلامی ایران** ارتقا یافت. کلیه تاریخ‌ها مجهز به **تقویم شمسی (`HrmShamsiDateInput`)** و تمامی مبالغ به‌صورت صریح به **ریال** (و حروف فارسی در اسناد چاپی) ارائه شده‌اند.

## ۱. مدل داده و موتور محاسباتی جدید
- **جدول جدید `Hrm_IRC_Clearance` (`HrmIrcClearance`)**: چک‌لیست مفاصاحساب ۵ واحدی پایان خدمت:
  1. فناوری اطلاعات (IT) — تحویل سیستم، ایمیل و دسترسی‌ها
  2. انبار و اموال — تحویل تجهیزات جمعی‌سپاری‌شده
  3. مالی و حسابداری — تسویه تنخواه و بدهی‌ها
  4. رفاه و تسهیلات — کنترل و کسر خودکار مانده وام‌های فاز ۷ (`Hrm_WEL_Loan`)
  5. منابع انسانی و حراست — تحویل کارت، قطع بیمه و گواهی اشتغال
- **موتور `HrLaborEnterpriseEngine.cs`**:
  - محاسبه سنوات خدمت (ماده ۲۴ قانون کار، حداکثر ۳۰ سال)
  - بازخرید مرخصی استحقاقی ذخیره‌شده (ماده ۶۶ و ۷۱ قانون کار)
  - عیدی پایان‌سال متناسب با کارکرد سال جاری (۶۰ روز مزد به نسبت ۳۶۵ روز)
  - کسر خودکار مانده وام‌های فعال فاز ۷ + بدهی‌های چک‌لیست مفاصاحساب
  - خالص پرداختی به **ریال** + تبدیل خودکار به حروف فارسی (`HrOfficialPayslipService.NumberToPersianWords`)

## ۲. اندپوینت‌های جدید (`HrLaborController.cs` و `HrSelfServiceController.cs`)
- `GET /api/hrm/HrLabor/analytics`: داشبورد ریسک انضباطی و داده‌های نمودارهای Chart.js
- `POST /api/hrm/HrLabor/warnings` و `GET /api/hrm/HrLabor/warnings/{id}/print`
- `POST /api/hrm/HrLabor/violations` و `POST /api/hrm/HrLabor/hearings`
- `PUT /api/hrm/HrLabor/grievances/{id}/respond`
- `GET /api/hrm/HrLabor/settlements` و `GET /api/hrm/HrLabor/terminations/{id}/settlement`
- `POST /api/hrm/HrLabor/terminations`، `PUT /api/hrm/HrLabor/terminations/{id}/clearance/{cid}` و `POST /api/hrm/HrLabor/terminations/{id}/finalize`
- `GET /api/hrm/HrSelfService/my-labor` و `POST /api/hrm/HrSelfService/my-labor/grievance` (ثبت شکایت و گزارش محرمانه)

## ۳. چاپ رسمی A4 آفلاین (`wwwroot/js/hrm-print.js`)
- `hrmPrint.exitSettlement`: برگه رسمی مفاصاحساب و تسویه‌حساب پایان خدمت با اقرارنامه قانونی، جدول مطالبات/کسور به ریال و حروف، و جدول ۵ واحد مفاصاحساب.
- `hrmPrint.disciplinaryNotice`: ابلاغیه رسمی اخطار کتبی انضباطی با شماره ابلاغیه، تاریخ شمسی و محل امضا.

## ۴. رابط کاربری (`LaborHub.razor` و `SelfServiceHub.razor`)
- تب **«تسویه‌حساب و مفاصاحساب» (`LaborSettlementTab.razor`)**: محاسبه‌گر تعاملی قانون کار، کسر خودکار وام فاز ۷، امضای چک‌لیست ۵ واحدی، نهایی‌سازی و چاپ A4.
- تب **«داشبورد ریسک و ثبت سریع» (`LaborAnalyticsTab.razor`)**: نمودارهای Chart.js، جدول امتیاز ریسک انضباطی، فرم‌های سریع با تقویم شمسی و چاپ A4 اخطارها.
- تب **«روابط کار و شکایات من» (`MyLaborTab.razor`)** در `SelfServiceHub.razor`.
