using System.Reflection;
using System.Security.Claims;
using Inventory.Api.Controllers;
using Inventory.Api.Infrastructure;
using Inventory.Api.Services;
using Inventory.Api.Services.Core;
using Inventory.Api.Services.Reports;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Inventory.Shared.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Db = Inventory.Api.Data;

// Direct controller and attached MVC action-filter checks; not an HTTP host or a substitute for login tests.
internal static class ReturnEndpointChecks
{
    public static async Task RunAsync(Db.AppDbContext db, DefaultHttpContext http, InventoryService service,
        Db.Transaction source, int foreignId, SaleChequeReturnCommand command, Action<bool, string> check)
    {
        var user = new Db.User { Username = "returns-operator", Role = "Operator" };
        var role = new Role { Name = "returns-test" };
        var permissions = new[] { ("Orders", "Update"), ("Orders", "Create"), ("Orders", "ViewProfit"),
            ("Shop", "OrderReports.View"), ("Shop", "Sale.Manage"), ("Shop", "Purchase.Manage"),
            ("Shop", "Purchase.View"), ("Shop", "Sale.View"), ("Orders", "Read"),
            ("Shop", "Scrap.View"), ("Shop", "Scrap.Manage") }
            .Select(p => new Permission { Module = p.Item1, Action = p.Item2 }).ToDictionary(p => p.Module + "." + p.Action);
        db.AddRange(user, role); db.Permissions.AddRange(permissions.Values);
        await db.SaveChangesAsync();
        db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = role.Id });
        await db.SaveChangesAsync();
        async Task Grant(params string[] names)
        {
            db.RolePermissions.RemoveRange(await db.RolePermissions.Where(g => g.RoleId == role.Id).ToListAsync());
            await db.SaveChangesAsync();
            db.RolePermissions.AddRange(names.Select(n => new RolePermission { RoleId = role.Id, PermissionId = permissions[n].Id }));
            await db.SaveChangesAsync();
        }
        // Keep the same authenticated principal throughout, including an obsolete profit claim.
        http.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Role, "Operator"), new Claim(ClaimTypes.Name, user.Username), new Claim("permission", "Orders.ViewProfit") }, "test"));
        var effective = new EffectivePermissions(db);
        var context = new ControllerContext { HttpContext = http };
        var orders = new OrdersController(service, effective) { ControllerContext = context };
        var reports = new OperationsReportsController(db, new OperationsReportsService(db)) { ControllerContext = context };
        using var services = new ServiceCollection().AddSingleton(db).AddSingleton<IEffectivePermissions>(effective).BuildServiceProvider();
        async Task<bool> Admits(string name, int id)
        {
            var type = typeof(OrdersController);
            var method = type.GetMethod(name)!;
            var filters = new List<IFilterMetadata> { type.GetCustomAttribute<ModulePermissionAttribute>()!.CreateInstance(services),
                method.GetCustomAttribute<RequirePermissionAttribute>()!.CreateInstance(services) };
            http.Request.Method = HttpMethods.Post;
            var action = new ActionContext(http, new RouteData(), new ControllerActionDescriptor
                { ControllerName = "Orders", ControllerTypeInfo = type.GetTypeInfo(), ActionName = name, MethodInfo = method });
            var arguments = new Dictionary<string, object?> { ["id"] = id,
                [method.GetParameters()[1].Name!] = name == nameof(orders.PostReturn) ? command : new SaleChequeReturnPreviewRequest() };
            var executing = new ActionExecutingContext(action, filters, arguments, orders);
            foreach (var filter in filters.Cast<IAsyncActionFilter>())
            {
                bool passed = false;
                await filter.OnActionExecutionAsync(executing, () => {
                    passed = true; return Task.FromResult(new ActionExecutedContext(action, filters, orders));
                });
                if (!passed && executing.Result is ObjectResult { StatusCode: 403 }) return false;
                if (!passed) throw new Exception("Unexpected action filter result");
            }
            return true;
        }
        async Task<bool> AdmitsFinder(string name)
        {
            var type = typeof(OrdersController);
            var method = type.GetMethod(name)!;
            var filters = new List<IFilterMetadata> { type.GetCustomAttribute<ModulePermissionAttribute>()!.CreateInstance(services) };
            http.Request.Method = "GET";
            var action = new ActionContext(http, new RouteData(), new ControllerActionDescriptor
                { ControllerName = "Orders", ControllerTypeInfo = type.GetTypeInfo(), ActionName = name, MethodInfo = method });
            var executing = new ActionExecutingContext(action, filters, new Dictionary<string, object?>(), orders);
            bool passed = false;
            await ((IAsyncActionFilter)filters[0]).OnActionExecutionAsync(executing, () => {
                passed = true; return Task.FromResult(new ActionExecutedContext(action, filters, orders));
            });
            return passed;
        }
        foreach (var (grant, allowed) in new[] { ("Shop.Purchase.View", true), ("Shop.Purchase.Manage", true),
            ("Orders.Read", true), ("Shop.Sale.View", false), ("Orders.Create", false) })
        {
            await Grant(grant);
            check(await AdmitsFinder(nameof(orders.PurchaseReturnProducts)) == allowed && await AdmitsFinder(nameof(orders.PurchaseReturnLines)) == allowed,
                $"purchase finder GET authorization: {grant} = {allowed}");
        }
        async Task<bool> AdmitsScrap(string name)
        {
            var type = typeof(ScrapController);
            var method = type.GetMethod(name)!;
            var filters = new List<IFilterMetadata> { method.GetCustomAttribute<RequirePermissionAttribute>()!.CreateInstance(services) };
            http.Request.Method = name == nameof(ScrapController.Create) ? "POST" : "GET";
            var controller = new ScrapController(service, db) { ControllerContext = context };
            var action = new ActionContext(http, new RouteData(), new ControllerActionDescriptor
                { ControllerName = "Scrap", ControllerTypeInfo = type.GetTypeInfo(), ActionName = name, MethodInfo = method });
            var executing = new ActionExecutingContext(action, filters, new Dictionary<string, object?>(), controller);
            bool passed = false;
            await ((IAsyncActionFilter)filters[0]).OnActionExecutionAsync(executing, () => {
                passed = true; return Task.FromResult(new ActionExecutedContext(action, filters, controller));
            });
            return passed;
        }
        foreach (var (grant, view, create) in new[] { ("Shop.Scrap.View", true, false), ("Shop.Scrap.Manage", true, true), ("Shop.Sale.Manage", false, false) })
        {
            await Grant(grant);
            check(await AdmitsScrap(nameof(ScrapController.Get)) == view && await AdmitsScrap(nameof(ScrapController.Create)) == create,
                $"scrap endpoint authorization: {grant} view={view}, create={create}");
        }
        var supplier = new Db.Party { Type = PartyType.Supplier, Name = "return endpoint supplier" };
        var product = new Db.Product { Name = "goods", Code = "ENDPOINT", Unit = "عدد" };
        db.AddRange(supplier, product); await db.SaveChangesAsync();
        var date = source.Date.AddMonths(1);
        var purchase = await service.CreateOrderAsync(new OrderCommand { Type = TransactionType.Purchase, WarehouseId = source.WarehouseId,
            Date = date.AddDays(-1), PartyId = supplier.Id, PaymentMethod = PaymentMethod.Cash,
            Lines = new() { new() { ProductId = product.Id, Quantity = 3, Price = 40 } } }, trackShopCash: false);
        var charged = await service.CreateOrderAsync(new OrderCommand { Type = TransactionType.Sale, WarehouseId = source.WarehouseId,
            Date = date, PartyId = source.PartyId!.Value, PaymentMethod = PaymentMethod.Cheque,
            Lines = new() { new() { ProductId = product.Id, Quantity = 1, Price = 100 } },
            Cheques = new() { new() { Number = "TEST", Amount = 125, DueDate = date.AddMonths(1) } },
            ChequeCharge = InvoiceInstallmentCalculation.CreateInterestOnly(100, 25, 1).CreateSaleChequeCharge(100, 25, 30) }, "test");

        var actions = new[] { nameof(orders.PreviewReturn), nameof(orders.PostReturn) };
        foreach (var (grant, saleAllowed, purchaseAllowed) in new[] {
            ("Shop.OrderReports.View", false, false), ("Orders.Create", false, false),
            ("Shop.Purchase.Manage", false, true), ("Shop.Sale.Manage", true, false), ("Orders.Update", true, true) })
        {
            await Grant(grant);
            foreach (var action in actions)
                check(await Admits(action, source.Id) == saleAllowed && await Admits(action, purchase.Id) == purchaseAllowed,
                    $"both attached POST filters: {action} / {grant} (sale={saleAllowed}, purchase={purchaseAllowed})");
        }
        var preview = Body(await orders.PreviewReturn(source.Id, new() { Date = command.Date, Lines = command.Lines }));
        check(preview.TotalCredit == command.ConfirmedTotalCredit, "Update-only operator can preview an ordinary return without Create");
        var posted = Body(await orders.PostReturn(source.Id, command));
        check(posted.TotalCredit == preview.TotalCredit && (await db.Transactions.AsNoTracking().SingleAsync(t => t.Id == posted.Id)).ReturnedBy == user.Username,
            "return endpoint records the authenticated actor and confirmed credit");
        await Grant("Shop.Sale.Manage");
        foreach (var action in actions) check(!await Admits(action, foreignId), $"{action} denies an out-of-company id to the sale manager");
        check((await reports.GetOrderReport(TransactionType.Purchase)).Result is ObjectResult { StatusCode: 403 },
            "sales-only manager cannot read a purchase report");

        await Grant("Shop.OrderReports.View", "Orders.ViewProfit");
        var detailed = Body(await reports.GetOrderReport(TransactionType.Sale, date, date, hasChequeIncome: true));
        var visible = Body(await orders.GetById(charged.Id));
        check(detailed.TotalAmount == 125 && detailed.ChequeIncomeAmount == 25 && detailed.Trend.Single().Amount == 100 &&
            visible.Lines.Single().UnitCost == 40 && visible.TotalProfit == 60, "profit permission exposes the goods/cheque split and recorded cost");
        await Grant("Shop.OrderReports.View");
        check((await reports.GetOrderReport(TransactionType.Sale, date, date, hasChequeIncome: true)).Result is ObjectResult { StatusCode: 403 },
            "revoking effective profit permission blocks the cheque filter even with the old claim");
        var summary = Body(await reports.GetOrderReport(TransactionType.Sale, date, date));
        var hidden = Body(await orders.GetById(charged.Id));
        check(summary.TotalAmount == 125 && summary.GoodsAmount == 125 && summary.ChequeIncomeAmount == 0 &&
            summary.Events.Single().Amount == 125 && summary.Trend.Single().Amount == 125 && summary.TopParties.Single().TotalAmount == 125,
            "restricted summary, ledger, ranking and chart expose the same combined amount");
        check(hidden.TotalAmount == 125 && hidden.TotalProfit is null && hidden.NetProfit is null && hidden.CommissionAmount is null &&
            hidden.Lines.All(l => l.UnitCost is null && l.Profit is null && l.Commission is null), "invoice drill-down redacts cost, profit and commission after revocation");
    }

    private static T Body<T>(ActionResult<T> response) => response.Result is OkObjectResult { Value: T body }
        ? body : throw new Exception($"Expected OK {typeof(T).Name}, got {response.Result}");
}
