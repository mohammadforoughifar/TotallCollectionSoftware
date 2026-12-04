# مستندات توسعهٔ سازمانی فاز ۹ منابع انسانی — گزارش‌ساز پویا، اکسل واقعی و هوش تجاری هیئت‌مدیره (`Hrm_RPT_*`)

## خلاصه اجرایی
فاز ۹ ماژول «منابع انسانی پیشرفته (HRM)» از گزارش‌های ایستا و صوری به یک **مرکز کامل هوش تجاری (HRM BI) و گزارش‌ساز پویا** با خروجی‌های واقعی **Excel (`.xlsx` راست‌به‌چپ فارسی با `ClosedXML`)**، **CSV فارسی (UTF-8 BOM)** و **چاپ رسمی A4 آفلاین** ارتقا یافت. کلیه مبالغ به **ریال** و تمامی تاریخ‌ها و برچسب‌های زمانی به **تقویم شمسی** هستند.

## ۱. موتور گزارش‌ساز پویا و هوش تجاری (`Services/HrReportEnterpriseEngine.cs`)
- **۹ منبع دادهٔ زنده از فازهای ۱ تا ۸**:
  1. `Hrm_EMP_Person` — فهرست جامع پرسنل و حقوق پایه (ریال)
  2. `Hrm_PAY_Payslip` — فیش‌ها و هزینه‌های حقوق و دستمزد (ریال)
  3. `Hrm_ATT_Monthly` — کارکرد، اضافه‌کار و تأخیر ماهانه
  4. `Hrm_ATT_LeaveRequest` — درخواست‌های مرخصی با تاریخ شمسی
  5. `Hrm_LMS_Enrollment` — آموزش و توسعه کارکنان (فاز ۶)
  6. `Hrm_WEL_Loan` — وام و تسهیلات پرسنلی (فاز ۷ — ریال)
  7. `Hrm_WEL_Insurance` — بیمه تکمیلی درمان (فاز ۷ — ریال)
  8. `Hrm_IRC_Case` — پرونده‌های روابط کار و مهلت SLA (فاز ۸)
  9. `Hrm_IRC_Termination` — پایان خدمت و تسویه‌حساب قانون کار (فاز ۸ — ریال)
- **فیلترهای ترکیبی**: واحد سازمانی، بازه تاریخ شمسی (`<HrmShamsiDateInput>` از/تا)، سال/ماه شمسی و جستجوی متنی آزاد + محاسبه خودکار **جمع کل ستون‌های مالی (ریال)**.
- **خروجی واقعی اکسل فارسی (`.xlsx`)**: ساخته شده با `ClosedXML` (`RightToLeft = true`, سرستون رنگی، فرمت عددی `#,##0`, ردیف جمع کل).
- **هوش تجاری و بسته هیئت‌مدیره (`BuildExecutiveBoardPackAsync`)**: تجمیع زندهٔ هزینه‌های کل سرمایه انسانی (حقوق و بیمه کارفرما فاز ۴ + بیمه تکمیلی و بن‌های رفاهی فاز ۷ + آموزش فاز ۶ + ذخیره سنوات فاز ۸) به **ریال** و محاسبه **کارت امتیاز زندهٔ واحدهای سازمانی (A/B/C/D)**.

## ۲. اندپوینت‌های جدید (`HrReportController.cs`)
- `GET /api/hrm/HrReport/builder/meta`
- `POST /api/hrm/HrReport/builder/preview`
- `POST /api/hrm/HrReport/builder/export/xlsx` و `POST /api/hrm/HrReport/builder/export/csv`
- `GET /api/hrm/HrReport/reports/{code}/download?format=xlsx|csv`
- `GET /api/hrm/HrReport/bi/executive-pack?year=1405&monthNo=9`

## ۳. چاپ رسمی A4 آفلاین (`wwwroot/js/hrm-print.js?v=3`) و رابط کاربری (`ReportHub.razor`)
- تب **«گزارش‌ساز پویا و اکسل» (`ReportBuilderTab.razor`)**: پیش‌نمایش زنده، دانلود مستقیم `.xlsx` و `.csv`، ذخیره در کتابخانه گزارش‌ها و چاپ A4 افقی (`hrmPrint.dynamicReport`).
- تب **«هوش تجاری و هیئت‌مدیره» (`ReportBiExecutiveTab.razor`)**: نمودارهای تعاملی Chart.js، کارت امتیاز زنده واحدها و چاپ بسته جامع هیئت‌مدیره A4 (`hrmPrint.executiveBoardPack`).
- ارتقای دکمه «خروجی» در تب «گزارش‌ها» برای دانلود واقعی فایل اکسل فارسی از طریق `hrmPrint.downloadBase64`.
