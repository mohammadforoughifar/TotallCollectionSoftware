using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Data;

/// <summary>
/// DbContext اختصاصی و کاملاً مستقل برای ماژول «منابع انسانی پیشرفته (HRM)» — ۱۶ فاز، ۱۶۰ جدول با پیشوند یکتای Hrm_*.
/// هیچ وابستگی به جداول هسته (AppDbContext)، منابع انسانی اصلی (HrMain/HrCore/Fa*)،
/// منابع انسانی فروغ آریا و منابع انسانی بن‌سازه (RadisHr) ندارد.
/// </summary>
public partial class HrmDbContext : DbContext
{
    public HrmDbContext(DbContextOptions<HrmDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder mb)
    {
        base.OnModelCreating(mb);

        // نگاشت مستقل هر ۱۶ فاز ماژول منابع انسانی پیشرفته (۱۶۰ جدول با پیشوند Hrm_*)
        // Compatibility only: retain old tables and audit history without operational consumers.
        // No branch grants or branch calendar settings are consulted by current HRM workflows.
        HrmBranchCalendarModel.Apply(mb);
        HrmLegacyBranchModel.Apply(mb);
        HrmBranchAccessModel.Apply(mb); // نگهداری تاریخچهٔ قدیمی؛ دیگر منبع مجوز دسترسی نیست.
        HrmPhase1Model.Apply(mb);   // فاز ۱:  پایه و سازمان              (Hrm_BAS_*)
        HrmPhase2Model.Apply(mb);   // فاز ۲:  پرسنل و پرونده             (Hrm_EMP_*)
        HrmPhase3Model.Apply(mb);   // فاز ۳:  حضور و کارکرد              (Hrm_ATT_*)
        HrmPhase4Model.Apply(mb);   // فاز ۴:  حقوق و دستمزد              (Hrm_PAY_*)
        HrmPhase5Model.Apply(mb);   // فاز ۵:  ارزیابی عملکرد             (Hrm_PRF_*)
        HrmPhase6Model.Apply(mb);   // فاز ۶:  آموزش و توسعه             (Hrm_LMS_*)
        HrmPhase7Model.Apply(mb);   // فاز ۷:  رفاه و خدمات               (Hrm_WEL_*)
        HrmPhase8Model.Apply(mb);   // فاز ۸:  روابط کار و انضباط         (Hrm_IRC_*)
        HrmPhase9Model.Apply(mb);   // فاز ۹:  گزارش‌ها و داشبورد         (Hrm_RPT_*)
        HrmPhase10Model.Apply(mb);  // فاز ۱۰: خودخدمتی کارکنان           (Hrm_SSP_*)
        HrmPhase11Model.Apply(mb);  // فاز ۱۱: مهاجرت داده                (Hrm_MIG_*)
        HrmPhase12Model.Apply(mb);  // فاز ۱۲: تحلیل استعداد و هوش مصنوعی (Hrm_AIT_*)
        HrmPhase13Model.Apply(mb);  // فاز ۱۳: کارگزینی و جذب استعداد     (Hrm_REC_*)
        HrmPhase14Model.Apply(mb);  // فاز ۱۴: توسعه و جانشین‌پروری       (Hrm_SUC_*)
        HrmPhase15Model.Apply(mb);  // فاز ۱۵: داشبورد تحلیلی             (Hrm_ANL_*)
        HrmPhase16Model.Apply(mb);  // فاز ۱۶: استودیوی داشبورد بصری      (Hrm_DBV_*)
        HrmPhase17Model.Apply(mb);  // فاز ۱۷: سابقهٔ بیمهٔ ماه‌به‌ماه     (Hrm_INS_*)
    }
}
