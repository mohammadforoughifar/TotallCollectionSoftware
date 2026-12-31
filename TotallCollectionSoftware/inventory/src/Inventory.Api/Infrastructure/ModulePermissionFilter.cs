using System.Reflection;
using Inventory.Api.Services.Core;
using Inventory.Api.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Inventory.Api.Infrastructure;

/// <summary>
/// RBAC عملیاتی برای کنترلرهای CRUD قدیمی که پیش‌تر فقط نقش کلی Admin/Operator را
/// بررسی می‌کردند. GET/POST/PUT/PATCH/DELETE به‌ترتیب به Read/Create-or-Update/
/// Update/Delete نگاشت می‌شوند. برای عملیات غیرمعمول نگاشت صریح زیر استفاده می‌شود.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class ModulePermissionAttribute : TypeFilterAttribute
{
    public ModulePermissionAttribute(string module) : this(module, "Read") { }

    /// <param name="module">نام ماژول در RbacSeeder</param>
    /// <param name="readAction">اکشن لازم برای GET؛ برای گزارش‌های بخش‌محور مانند Kardex متفاوت است.</param>
    public ModulePermissionAttribute(string module, string readAction) : base(typeof(ModulePermissionFilter))
    {
        Arguments = new object[] { module, readAction };
    }
}

public sealed class ModulePermissionFilter : IAsyncActionFilter
{
    private readonly IEffectivePermissions _permissions;
    private readonly AppDbContext _db;
    private readonly string _module;
    private readonly string _readAction;

    private sealed record PermissionTarget(string Module, string Action);

    // کنترلرهایی که یک route آن‌ها به ماژول/اکشن متفاوتی تعلق دارد یا HTTP verb آن
    // به‌تنهایی معنا را مشخص نمی‌کند. هر مورد خارج از این فهرست با قاعدهٔ CRUD کنترل می‌شود.
    private static readonly IReadOnlyDictionary<string, PermissionTarget> Overrides =
        new Dictionary<string, PermissionTarget>(StringComparer.Ordinal)
        {
            ["Stock.Adjust"] = new("Stock", "Update"),
            ["Settings.Save"] = new("Settings", "Update"),
            ["Referrers.GetWallets"] = new("ReferrerWallets", "Read"),
            ["Referrers.GetPayments"] = new("ReferrerWallets", "Read"),
            ["Referrers.AddPayment"] = new("ReferrerWallets", "Update"),
            ["Referrers.DeletePayment"] = new("ReferrerWallets", "Update"),
            ["ExpenseReceipts.Upload"] = new("Expenses", "Update"),
            ["ExpenseReceipts.Delete"] = new("Expenses", "Update"),
            ["Expenses.IssuedChequeStatus"] = new("Expenses", "Update"),
            ["Expenses.ReceivedChequeStatus"] = new("Expenses", "Update"),
            ["ShopWarranty.FinalizeWarranty"] = new("Repairs", "Update"),
            ["ShopWarranty.ReceiveCredit"] = new("Repairs", "Update"),
            ["ShopWarranty.ReverseCredit"] = new("Repairs", "Update"),
            ["Repairs.ReceiveWarrantyCredit"] = new("Repairs", "Update"),
            ["Repairs.ReverseWarrantyCredit"] = new("Repairs", "Update"),
            ["ShopTradeIn.FinalizeTradeIn"] = new("Repairs", "Update"),
            ["ShopTradeIn.Use"] = new("Repairs", "Update"),
            ["Orders.CreateProforma"] = new("Orders", "Create"),
            ["Orders.ConvertProforma"] = new("Orders", "Create"),
            ["Orders.CancelProforma"] = new("Orders", "Update"),
            ["Orders.ReconcileCash"] = new("Orders", "Update"),
            ["Orders.ReceiveCredit"] = new("Orders", "Update"),
            ["Orders.ReverseCreditReceipt"] = new("Orders", "Update"),
            ["Orders.PreviewReturn"] = new("Orders", "Update"),
            ["Orders.PostReturn"] = new("Orders", "Update"),
            ["Orders.PreviewChequeReturn"] = new("Orders", "Update"),
            ["Orders.ReturnChequeOrder"] = new("Orders", "Update"),
            ["Orders.RefundCredit"] = new("Orders", "Update"),
            ["Orders.AllocateCredit"] = new("Orders", "Update"),
            ["Orders.CancelChequeOrder"] = new("Orders", "Delete"),

            // ================== پل فروشگاهی ← مؤدیان (ماژول MoadianShop) ==================
            // خواندنِ صف/پیش‌نمایش/فهرست‌ها = View (قاعدهٔ GET). این‌ها سطح دقیق‌تری دارند:
            ["MoadianShop.SaveSettings"] = new("MoadianShop", "Settings"),
            // هم‌گام‌سازی اطلاعات پایهٔ کالا/واحد از سامانهٔ مؤدیان (تماس با سامانه)
            ["MoadianShop.SyncCodes"] = new("MoadianShop", "Settings"),

            // اعتبارسنجی و انتخاب حالت، بخشی از آماده‌سازی ارسال است
            ["MoadianShop.Validate"] = new("MoadianShop", "Send"),
            ["MoadianShop.ValidateAll"] = new("MoadianShop", "Send"),
            ["MoadianShop.SetMode"] = new("MoadianShop", "Send"),

            // ارسال (تک‌سند، از روی فاکتور، و بستهٔ تجمیعی)
            ["MoadianShop.SendNow"] = new("MoadianShop", "Send"),
            ["MoadianShop.SendSale"] = new("MoadianShop", "Send"),
            ["MoadianShop.SendBatch"] = new("MoadianShop", "Send"),
            ["MoadianShop.CloseBatch"] = new("MoadianShop", "Send"),
            ["MoadianShop.CloseTodayBatch"] = new("MoadianShop", "Send"),

            // استعلام وضعیت از کارپوشه (فقط خواندن از سامانه)
            ["MoadianShop.Inquire"] = new("MoadianShop", "Inquiry"),
            ["MoadianShop.InquireAll"] = new("MoadianShop", "Inquiry"),
            ["MoadianShop.InquireBatch"] = new("MoadianShop", "Inquiry"),

            // گزارش تطبیق و داشبورد سلامت
            ["MoadianShop.GetReconciliation"] = new("MoadianShop", "Reports"),
            ["MoadianShop.GetHealth"] = new("MoadianShop", "Reports"),

            // نگاشت کالا/طرف حساب و کشویی‌های اطلاعات پایهٔ مؤدیان
            ["MoadianShop.GetLookups"] = new("MoadianShop", "Maps"),
            ["MoadianShop.GetGoodsMaps"] = new("MoadianShop", "Maps"),
            ["MoadianShop.SaveGoodsMap"] = new("MoadianShop", "Maps"),
            ["MoadianShop.GetPartyMaps"] = new("MoadianShop", "Maps"),
            ["MoadianShop.SavePartyMap"] = new("MoadianShop", "Maps"),
            ["MoadianShop.AutoLink"] = new("MoadianShop", "Maps"),

            // وضعیت اتصال/سال مالی (خواندنی، از ماژول مؤدیان)
            ["MoadianShop.GetLinkStatus"] = new("MoadianShop", "View")
        };

    public ModulePermissionFilter(IEffectivePermissions permissions, AppDbContext db, string module, string readAction)
    {
        _permissions = permissions;
        _db = db;
        _module = module;
        _readAction = readAction;
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.ActionDescriptor is not ControllerActionDescriptor descriptor)
        {
            context.Result = Denied("کنترل دسترسی این عملیات قابل تشخیص نیست.");
            return;
        }

        // اکشن‌هایی که صریحاً [AllowAnonymous] هستند (مثل دانلود فایل نمونهٔ اکسل)
        // نباید با فیلتر مجوز ماژول مسدود شوند؛ وگرنه لینک بدون هدر توکن ۴۰۳ می‌گیرد.
        if (descriptor.MethodInfo.GetCustomAttribute<AllowAnonymousAttribute>() is not null
            || descriptor.ControllerTypeInfo.GetCustomAttribute<AllowAnonymousAttribute>() is not null)
        {
            await next();
            return;
        }

        var target = ResolveTarget(context, descriptor);
        if (target is null)
        {
            context.Result = Denied("برای این عملیات سطح دسترسی تعریف نشده است.");
            return;
        }

        var user = context.HttpContext.User;
        var allowed = false;
        if (user.Identity?.IsAuthenticated == true)
        {
            allowed = await _permissions.IsLegacyAdminAsync(user);
            if (!allowed)
            {
                var permissions = await _permissions.GetAsync(user);
                allowed = await ShopPermissionAuthorizer.AllowsAsync(_db, context, permissions, target.Module, target.Action)
                    // ثبت‌کنندهٔ هزینه نیز باید بتواند رسید را بارگذاری، جایگزین یا حذف کند.
                    || (descriptor.ControllerName == "ExpenseReceipts" &&
                        (descriptor.ActionName is "Upload" or "Delete") &&
                        await ShopPermissionAuthorizer.AllowsAsync(_db, context, permissions, "Expenses", "Create"));
            }
        }
        if (!allowed)
        {
            context.Result = Denied("شما مجوز لازم برای این عملیات را ندارید.");
            return;
        }

        await next();
    }

    private PermissionTarget? ResolveTarget(ActionExecutingContext context, ControllerActionDescriptor descriptor)
    {
        if (Overrides.TryGetValue($"{descriptor.ControllerName}.{descriptor.ActionName}", out var specific))
            return specific;

        if (descriptor.ControllerName == "Expenses" && (descriptor.ActionName is "CreateIssuedCheque" or "CreateReceivedCheque") &&
            context.ActionArguments.TryGetValue("cmd", out var chequeCommand) &&
            chequeCommand is Inventory.Shared.Dtos.ExpenseChequeCreateCommand { Expense.Id: > 0 })
            return new PermissionTarget("Expenses", "Update");

        var method = context.HttpContext.Request.Method;
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method))
            return new PermissionTarget(_module, _readAction);
        if (HttpMethods.IsPut(method) || HttpMethods.IsPatch(method))
            return new PermissionTarget(_module, "Update");
        if (HttpMethods.IsDelete(method))
            return new PermissionTarget(_module, "Delete");
        if (HttpMethods.IsPost(method))
            return new PermissionTarget(_module, HasExistingEntity(context) ? "Update" : "Create");

        // مسیرهایی با verb ناشناخته تا زمان تعریف policy صریح، fail-closed باقی می‌مانند.
        return null;
    }

    /// <summary>
    /// در APIهای قدیمی Save با POST هم ایجاد و هم ویرایش انجام می‌دهد. اگر مدل ورودی
    /// شناسهٔ مثبت داشته باشد، همان فراخوانی باید مجوز Update داشته باشد، نه Create.
    /// </summary>
    private static bool HasExistingEntity(ActionExecutingContext context)
    {
        foreach (var value in context.ActionArguments.Values)
        {
            if (value is null) continue;
            var property = value.GetType().GetProperty("Id");
            if (property is null) continue;
            var raw = property.GetValue(value);
            // Nullable<int> هنگام boxing نیز (اگر مقدار داشته باشد) به int تبدیل می‌شود.
            if (raw is int id && id > 0) return true;
        }
        return false;
    }

    private static ObjectResult Denied(string message) => new(new { message }) { StatusCode = StatusCodes.Status403Forbidden };
}
