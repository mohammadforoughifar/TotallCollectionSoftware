# گزارش تفکیک کامل ماژول «منابع انسانی پیشرفته (HRM — ۱۶ فاز)»

این ماژول به‌طور کامل از دو ماژول دیگر منابع انسانی (**منابع انسانی اصلی** `HrMain/HrCore/Fa*`، **منابع انسانی فروغ آریا** و **منابع انسانی بن‌سازه** `RadisHr`) در همهٔ لایه‌ها تفکیک شد:

---

## ۱) تفکیک در سطح دیتابیس و جداول SQL (`Hrm_*`)

- **DbContext کاملاً مستقل:** `Inventory.Api/Modules/Hrm/Data/HrmDbContext.cs` (+ فایل‌های `HrmDbContext.Phase1.cs` تا `HrmDbContext.Phase16.cs`)
- **پاک‌سازی کامل `AppDbContext` و `DbInitializer`:** هیچ `DbSet` یا `HrmPhase*Model` یا اسکیما/سیدری از این ماژول در هستهٔ اصلی (`AppDbContext`) باقی نمانده است.
- **پیشوند یکتا در SQL:** تمام **۱۶۰ جدول** این ماژول با پیشوند یکتای `Hrm_` (در ۱۶ گروه ۳حرفی زیر) ساخته می‌شوند و هیچ ماژول دیگری در دیتابیس پیشوند `Hrm_` ندارد:

| فاز | نام بخش | پیشوند جداول SQL | تعداد جدول | مسیر API مستقل | مسیر صفحه (UI) |
|---:|---|---|---:|---|---|
| ۱ | پایه و سازمان | `Hrm_BAS_*` | ۱۰ | `/api/hrm/HrBase` | `/hrm/base` |
| ۲ | پرسنل و پرونده | `Hrm_EMP_*` | ۱۰ | `/api/hrm/HrPersonnel` | `/hrm/personnel` |
| ۳ | حضور و کارکرد | `Hrm_ATT_*` | ۱۰ | `/api/hrm/HrAttendance` | `/hrm/attendance` |
| ۴ | حقوق و دستمزد | `Hrm_PAY_*` | ۱۰ | `/api/hrm/HrPayroll` | `/hrm/payroll` |
| ۵ | ارزیابی عملکرد | `Hrm_PRF_*` | ۱۰ | `/api/hrm/HrPerformance` | `/hrm/performance` |
| ۶ | آموزش و توسعه | `Hrm_LMS_*` | ۱۰ | `/api/hrm/HrTraining` | `/hrm/training` |
| ۷ | رفاه و خدمات | `Hrm_WEL_*` | ۱۰ | `/api/hrm/HrWelfare` | `/hrm/welfare` |
| ۸ | روابط کار و انضباط | `Hrm_IRC_*` | ۱۰ | `/api/hrm/HrLabor` | `/hrm/labor` |
| ۹ | گزارش‌ها و داشبورد | `Hrm_RPT_*` | ۱۰ | `/api/hrm/HrReport` | `/hrm/reports` |
| ۱۰ | خودخدمتی کارکنان | `Hrm_SSP_*` | ۱۰ | `/api/hrm/HrSelfService` | `/hrm/self-service` |
| ۱۱ | مهاجرت داده | `Hrm_MIG_*` | ۱۰ | `/api/hrm/HrMigration` | `/hrm/migration` |
| ۱۲ | تحلیل استعداد و هوش مصنوعی | `Hrm_AIT_*` | ۱۰ | `/api/hrm/HrTalentAi` | `/hrm/talent-ai` |
| ۱۳ | کارگزینی و جذب استعداد | `Hrm_REC_*` | ۱۰ | `/api/hrm/HrRecruitment` | `/hrm/recruitment` |
| ۱۴ | توسعه و جانشین‌پروری | `Hrm_SUC_*` | ۱۰ | `/api/hrm/HrSuccession` | `/hrm/succession` |
| ۱۵ | داشبورد تحلیلی منابع انسانی | `Hrm_ANL_*` | ۱۰ | `/api/hrm/HrAnalytics` | `/hrm/analytics` |
| ۱۶ | استودیوی داشبورد بصری | `Hrm_DBV_*` | ۱۰ | `/api/hrm/HrDashboardVisual` | `/hrm/dashboard-studio` |

- فایل مرجع کوئری‌های شناسایی جداول در SSMS و SQLite:
  `inventory/src/Inventory.Api/Modules/Hrm/Data/Hrm_Tables_Reference.sql`

```sql
-- مشاهده تمام ۱۶۰ جدول این ماژول در SQL Server (SSMS):
SELECT t.name AS TableName, LEFT(t.name, 7) AS PhasePrefix, SUM(p.rows) AS [RowCount]
FROM sys.tables t
INNER JOIN sys.partitions p ON t.object_id = p.object_id AND p.index_id IN (0, 1)
WHERE t.name LIKE 'Hrm\_%' ESCAPE '\'
GROUP BY t.name
ORDER BY t.name;
```

---

## ۲) تفکیک کامل پوشه‌ها، سرویس‌ها و سورس‌کد

### بک‌اند (`inventory/src/Inventory.Api/Modules/Hrm/`)
- `HrmModuleExtensions.cs` — ثبت DI (`AddHrmModule`) و راه‌اندازی مستقل SQL Server/SQLite (`InitializeHrmModuleAsync`) در `Program.cs`
- `Data/HrmDbContext.cs` + `Data/HrmDbContext.Phase1..16.cs`
- `Data/Schema/` — ۱۷ فایل اسکیمای SQL
- `Data/Seed/` — ۱۶ فایل سیدر اولیه
- `Data/Hrm_Tables_Reference.sql` — فهرست کامل ۱۶۰ جدول + کوئری بازبینی
- `Entities/` — ۱۶ فایل Entity با فضای نام `Inventory.Api.Modules.Hrm.Entities`
- `Services/` — ۱۶ موتور و سرویس (`HrPayrollEngine`, `HrAttendanceEngine`, `HrRoadmapService`, ...) با فضای نام `Inventory.Api.Modules.Hrm.Services`
- `Controllers/` — `HrmControllerBase.cs` + ۱۶ کنترلر با فضای نام `Inventory.Api.Modules.Hrm.Controllers` و مسیر `/api/hrm/*`

### فرانت‌اند (`inventory/src/Inventory.Client/`)
- `Pages/Hrm/` — انتقال هر ۱۶ صفحهٔ Razor از `Pages/HrMain/` به پوشهٔ اختصاصی `Pages/Hrm/` با مسیرهای `/hrm/*`
- `Services/HrmNavigation.cs` — ناوبری مستقل (و حذف کامل بخش `پایه و سازمان (Hrm)` از `HrNavigation.cs`)
- `Layout/NavMenu.razor` — منوی مستقل **«منابع انسانی پیشرفته (HRM)»** در نوار کناری
- `Layout/MainLayout.razor` و `Services/TabService.cs` — عنوان نوار بالا، تب‌ها و نگهبان مسیر مستقل برای `/hrm/*`

---

## ۳) تفکیک کامل امنیت و دسترسی‌ها (RBAC)

- تعریف ماژول مجوز مستقل **`Hrm`** در `RbacSeeder.cs` با دسترسی‌های `Access`, `Read`, `Create`, `Update`, `Delete`, `Manage` و ۱۶ دسترسی تفکیکی برای هر فاز (`Hrm.Base` تا `Hrm.DashboardStudio`).
- افزودن گروه اختصاصی **«منابع انسانی پیشرفته (HRM)»** در صفحهٔ تنظیمات نقش‌ها (`Pages/Settings/Roles.razor`).
- تعریف سیاست امنیتی **`HrmAccess`** در `Program.cs` و اعمال آن روی `HrmControllerBase` برای **هر ۱۶ کنترلر** (شامل ۵ کنترلر فازهای ۸ تا ۱۲ که قبلاً بدون RBAC بودند).
