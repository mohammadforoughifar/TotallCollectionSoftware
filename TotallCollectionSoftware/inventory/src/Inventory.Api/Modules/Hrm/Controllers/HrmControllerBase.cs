using Inventory.Api.Controllers;
using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Inventory.Api.Modules.Hrm.Controllers;

/// <summary>
/// کنترلر پایهٔ اختصاصی ماژول «منابع انسانی پیشرفته (HRM)» — کاملاً تفکیک‌شده از سایر ماژول‌های HR.
/// • تمام کوئری‌های داده صرفاً از <see cref="_db"/> (<see cref="HrmDbContext"/>، جداول Hrm_*) اجرا می‌شوند.
/// • احراز هویت و مجوزهای RBAC به صورت مستقل زیر ماژول «Hrm» و سیاست «HrmAccess» اعمال می‌شوند.
/// </summary>
[Authorize(Policy = "HrmAccess")]
public abstract class HrmControllerBase : RbacControllerBase
{
    protected const string HrmModule = "Hrm";
    protected readonly HrmDbContext _db;
    protected readonly AppDbContext _rbacDb;

    protected HrmControllerBase(HrmDbContext hrmDb, AppDbContext rbacDb) : base(rbacDb)
    {
        _db = hrmDb;
        _rbacDb = rbacDb;
    }

    /// <summary>بررسی مجوز عملیات نوشتنی در ماژول مستقل Hrm (Access / Manage / اکشن / بخش).</summary>
    protected Task<IActionResult?> DenyHrmWriteAsync(string section, string action)
        => ForbiddenUnlessAnyAsync(HrmModule, "Access", "Manage", action, section);
}
