using System.Security.Claims;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace Inventory.Api.Data
{
    public class User { public int Id { get; set; } public string Username { get; set; } = ""; public string? Mobile { get; set; } public string? Email { get; set; } public string? FirstName { get; set; } public string? LastName { get; set; } public bool IsActive { get; set; } }
    public class AppDbContext(DbContextOptions<AppDbContext> o) : DbContext(o) { public DbSet<User> Users => Set<User>(); }
}
namespace Inventory.Api.Controllers
{
    public abstract class RbacControllerBase(Inventory.Api.Data.AppDbContext db) : ControllerBase
    {
        protected readonly Inventory.Api.Data.AppDbContext Db = db;
        protected Task<bool> HasAsync(string module, string action) => Task.FromResult(!User.IsInRole("NoWrite"));
        protected string MyUsername => User.Identity?.Name ?? "";
        protected int MyUserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var n) ? n : 0;
        protected Task<IActionResult?> ForbiddenUnlessAnyAsync(string module, params string[] actions)
            => Task.FromResult<IActionResult?>(User.IsInRole("NoWrite") ? new ForbidResult() : null);
    }
}
namespace Inventory.Api.Modules.Hrm.Services
{
    // Test stub: posting the payroll voucher is not exercised; only the calculate/payslip paths are.
    public static class HrPayrollAccountingService
    {
        public sealed record VoucherMappingInput(Dictionary<string, int>? Mapping);
        public sealed record VoucherPreview(short Year, byte MonthNo, string Message);
        public sealed record PostVoucherResult(int VoucherId, int LineCount, string Message);
        public static Task<VoucherPreview> BuildPreviewAsync(Inventory.Api.Modules.Hrm.Data.HrmDbContext db, Inventory.Api.Data.AppDbContext app, Inventory.Api.Services.Accounting.IAccountingService accounting, short year, byte month, CancellationToken ct)
            => Task.FromResult(new VoucherPreview(year, month, "stub"));
        public static Task<PostVoucherResult> PostPayrollVoucherAsync(Inventory.Api.Modules.Hrm.Data.HrmDbContext db, Inventory.Api.Data.AppDbContext app, Inventory.Api.Services.Accounting.IAccountingService accounting, VoucherMappingInput input, string userName, CancellationToken ct)
            => Task.FromResult(new PostVoucherResult(0, 0, "stub"));
        public static byte[] BuildJournalCsvBytes(VoucherPreview preview) => Array.Empty<byte>();
    }
    public static class HrReportEnterpriseEngine
    {
        public sealed record DynamicReportColumn(string Key, string Header, bool IsMoney = false, bool IsNumber = false);
        public sealed record DynamicReportResult(string Source, string Title, string Category, string GeneratedAt, string FilterSummary, List<DynamicReportColumn> Columns, List<Dictionary<string, object?>> Rows, Dictionary<string, decimal> Totals);
        public static byte[] BuildCsvBytes(DynamicReportResult report) => throw new NotImplementedException();
        public static byte[] BuildExcelBytes(DynamicReportResult report) => throw new NotImplementedException();
    }
    public sealed class HrDossierPdfData
    {
        public HrmEmpPerson Person { get; set; } = new(); public HrmEmpEmployment? Employment { get; set; }
        public string? UnitName { get; set; } public string? PositionTitle { get; set; } public string? GradeTitle { get; set; } public string? CompanyName { get; set; }
        public HrmEmpContact? Contact { get; set; }
        public List<HrmEmpEducation> Educations { get; set; } = new(); public List<HrmEmpExperience> Experiences { get; set; } = new();
        public List<HrmEmpBank> Banks { get; set; } = new(); public List<HrmEmpInsurance> Insurances { get; set; } = new();
        public List<HrmEmpFamily> Families { get; set; } = new(); public List<HrmEmpDocument> Documents { get; set; } = new();
        public List<HrmEmpDecree> Decrees { get; set; } = new(); public List<HrmEmpContract> Contracts { get; set; } = new();
        public List<HrmEmpGuarantee> Guarantees { get; set; } = new(); public List<HrmEmpMedicalExam> MedicalExams { get; set; } = new();
        public List<HrmEmpCertificate> Certificates { get; set; } = new(); public List<HrmEmpStatusLog> History { get; set; } = new();
    }
    public static class HrDossierPdfService { public static byte[] Build(HrDossierPdfData data) => throw new NotImplementedException(); }
}

namespace Inventory.Api.Services.Accounting
{
    public interface IAccountingService { }
}
