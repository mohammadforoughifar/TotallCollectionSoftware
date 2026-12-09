using System.Collections;
using System.Net;
using System.Text.Json;
using Inventory.Client.Pages;
using Inventory.Client.Pages.Orders;
using Inventory.Client.Services;
using Inventory.Client.Shared;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;

namespace QuickProductEntryTests;

public static class Tests
{
    public static async Task Run()
    {
        var checks = await DialogChecks();
        checks += await InvoiceChecks(TransactionType.Purchase);
        checks += await InvoiceChecks(TransactionType.Sale);
        checks += await PurchaseRialFormChecks();
        checks += await RepairChecks();
        checks += await PermissionChecks();
        checks += await TransportTests.Run();
        Console.WriteLine($"ALL {checks} QUICK PRODUCT ENTRY CHECKS PASSED (production-linked Razor components; synthetic services, not production HTTP/SQL).");
    }
    private static string Snapshot(object value) => JsonSerializer.Serialize(value, value.GetType());

    private static async Task<int> DialogChecks()
    {
        await using var h = new Harness();
        var fixture = h.Fixture;
        var selected = new List<Product>();
        QuickProductModal? modal = null;
        var root = await h.Render<QuickProductModal>(new()
        {
            ["Visible"] = false,
            ["DefaultWarehouseId"] = 7,
            ["WarehouseName"] = "انبار آزمایشی",
            ["VisibleChanged"] = EventCallback.Factory.Create<bool>(h, async visible => await h.Parameters(modal!, new() { ["Visible"] = visible })),
            ["OnCreated"] = EventCallback.Factory.Create<Product>(h, product => selected.Add(product))
        });
        modal = h.Capture.Last<QuickProductModal>();
        h.Check(!fixture.Calls.Any(), "hidden dialog makes no catalogue or write requests");
        async Task Open(string name = "کالای تازه", bool allowServices = true) => await h.Parameters(modal, new()
        {
            ["Visible"] = true, ["AllowServices"] = allowServices, ["InitialName"] = name,
            ["OnCreated"] = EventCallback.Factory.Create<Product>(h, product => selected.Add(product))
        });
        Product Draft() => Probe.Get<Product>(modal, "draft");
        await Open("  سیم نو  ");
        var html = await h.Html(root);
        h.Check(Draft().Name == "سیم نو" && html.Contains("data-quick-product") && html.Contains("ثبت و انتخاب"), "opening seeds the typed name and exposes the child save action");
        h.Check(html.Contains("انبار آزمایشی") && html.Contains("موجودی ایجاد نمی‌کند"), "the dialog explains warehouse scope and never promises initial stock");
        h.Check(Probe.Get<List<MeasureUnit>>(modal, "units").Count == 2 && Probe.Get<List<ProductCategory>>(modal, "categories").Count == 2, "active units and group choices come from existing read services");
        foreach (var name in new[] { "   ", new string('x', 201) })
        {
            Draft().Name = name;
            await h.Act(modal, "SaveAsync");
            h.Check(fixture.Saves.Count == 0 && modal.Visible && !string.IsNullOrEmpty(Probe.Get<string?>(modal, "error")), "invalid name stays editable without sending a write");
        }
        Draft().Name = "نام معتبر"; Draft().Code = new string('x', 51);
        await h.Act(modal, "SaveAsync");
        h.Check(fixture.Saves.Count == 0, "oversize code is rejected locally");
        Draft().Code = ""; Draft().Unit = " ";
        await h.Act(modal, "SaveAsync");
        h.Check(fixture.Saves.Count == 0, "goods require a nonempty unit");
        Draft().Unit = "عدد"; Draft().Category = "والد";
        await h.Act(modal, "SaveAsync");
        h.Check(fixture.Saves.Count == 0 && Probe.Get<string>(modal, "error").Contains("زیرگروه"), "parent categories cannot be selected through the quick flow");
        Draft().Category = "برگ";
        foreach (var bad in new[] { "-1", "12.5", "۱۲۳٫۵", "abc", "1,23" })
        {
            Probe.Set(modal, "purchaseText", bad);
            await h.Act(modal, "SaveAsync");
            h.Check(fixture.Saves.Count == 0 && !Probe.Get<bool>(modal, "saving"), "invalid new rial price is kept for correction: " + bad);
        }
        Draft().Id = 999; Draft().TotalStock = 1000; Draft().Name = "  سیم نو  "; Draft().Unit = "متر";
        Probe.Set(modal, "purchaseText", "۱۲٬۰۰۰"); Probe.Set(modal, "saleText", "25000");
        await h.Act(modal, "SaveAsync");
        var sent = fixture.Saves.Single(); var saved = selected.Single();
        h.Check(sent.Id == 0 && sent.TotalStock == 0 && sent.ReorderPoint == 0 && sent.IsActive, "quick definition sends a new active product, never an injected ID or stock movement");
        h.Check(sent.Name == "سیم نو" && sent.Code == "" && sent.Unit == "متر" && sent.Category == "برگ", "trimmed name, optional auto-code and selected leaf/unit are preserved");
        h.Check(sent.PurchasePrice == 12000 && sent.SalePrice == 25000 && sent.WarehouseId == 7, "Persian/Arabic digits and invoice warehouse survive request construction");
        h.Check(saved.Id > 0 && saved.Code.StartsWith("P-") && saved.AllowsFractionalQuantity == true && ReferenceEquals(saved, fixture.Products.Last()), "the exact returned record/ID/unit rule is passed back for selection");
        h.Check(!modal.Visible && selected.Count == 1, "success closes only the child through its visibility callback");
        await h.Act(modal, "SaveAsync");
        h.Check(fixture.Saves.Count == 1, "a closed dialog cannot submit again");

        await Open("خدمت ممنوع در خرید", allowServices: false);
        Draft().IsService = true;
        await h.Act(modal, "SaveAsync");
        h.Check(fixture.Saves.Count == 1 && modal.Visible, "purchase-only mode rejects a forged service selection");
        await h.Act(modal, "CloseAsync");
        await Open("خدمت نصب");
        Draft().IsService = true; Draft().Unit = "متر"; Draft().Category = "والد";
        Draft().WarehouseId = 88; Draft().PurchasePrice = 900;
        Probe.Set(modal, "purchaseText", "invalid-unused"); Probe.Set(modal, "saleText", "30000");
        await h.Act(modal, "SaveAsync");
        sent = fixture.Saves.Last();
        h.Check(sent.IsService && sent.Unit == "خدمت" && sent.WarehouseId is null && sent.Category is null && sent.PurchasePrice == 0, "service creation clears all goods-only properties");
        h.Check(sent.SalePrice == 30000 && selected.Last().IsService, "authorized service pricing and identity reach the caller");

        fixture.Auth.Permissions.Remove("Shop.Pricing.Manage");
        await Open("کالا بدون مجوز قیمت");
        html = await h.Html(root);
        h.Check(!html.Contains("-sale\"") && html.Contains("مجوز مدیریت قیمت‌گذاری"), "catalogue sale-price field respects its separate permission");
        Draft().SalePrice = 12345; Probe.Set(modal, "saleText", "99999");
        await h.Act(modal, "SaveAsync");
        h.Check(fixture.Saves.Last().SalePrice == 0, "hidden or forged sale prices are not submitted without pricing permission");
        fixture.Auth.Permissions.Add("Shop.Pricing.Manage");

        await Open("نامی که باید حفظ شود"); Draft().Code = "DUP";
        fixture.SaveOverride = _ => Task.FromException<Product>(new ApiException("کد کالا تکراری است.", 400));
        var previousSelected = selected.Count;
        await h.Act(modal, "SaveAsync");
        h.Check(modal.Visible && Draft().Name == "نامی که باید حفظ شود" && Draft().Code == "DUP" && Probe.Get<string>(modal, "error").Contains("تکراری"), "server rejection remains inline without losing the typed definition");
        h.Check(selected.Count == previousSelected && !Probe.Get<bool>(modal, "saving"), "a rejected write selects nothing and releases busy state");
        fixture.SaveOverride = null; Draft().Code = "FIXED";
        await h.Act(modal, "SaveAsync");
        h.Check(!modal.Visible && selected.Count == previousSelected + 1, "correcting the rejected form completes the original workflow");

        await Open("ثبت موفق با خطای انتخاب");
        var callbacks = 0;
        await h.Parameters(modal, new() { ["OnCreated"] = EventCallback.Factory.Create<Product>(h, _ => { if (++callbacks == 1) throw new InvalidOperationException("fixture selection failure"); }) });
        var before = fixture.Saves.Count;
        await h.Act(modal, "SaveAsync");
        h.Check(modal.Visible && Probe.Get<Product?>(modal, "savedProduct") is not null && (await h.Html(root)).Contains("انتخاب مورد ثبت‌شده"), "a post-save callback failure preserves the successful record");
        await h.Act(modal, "SaveAsync");
        h.Check(fixture.Saves.Count == before + 1 && callbacks == 2 && !modal.Visible, "retrying selection never creates the successfully saved product twice");

        await Open("ثبت کند");
        var pending = new TaskCompletionSource<Product>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.SaveOverride = _ => pending.Task;
        before = fixture.Saves.Count;
        var first = h.Act(modal, "SaveAsync");
        await h.Renderer.Dispatcher.InvokeAsync(() => { });
        await h.Act(modal, "SaveAsync"); await h.Act(modal, "CloseAsync");
        h.Check(fixture.Saves.Count == before + 1 && modal.Visible && Probe.Get<bool>(modal, "saving"), "double click and Escape cannot duplicate or abandon an in-flight submission");
        pending.SetResult(fixture.Saved(fixture.Saves.Last()));
        await first;
        h.Check(!modal.Visible, "one pending successful submission closes normally");

        await Open("پاسخ قدیمی");
        pending = new(TaskCreationOptions.RunContinuationsAsynchronously); fixture.SaveOverride = _ => pending.Task;
        previousSelected = selected.Count;
        first = h.Act(modal, "SaveAsync");
        await h.Renderer.Dispatcher.InvokeAsync(() => { });
        await h.Parameters(modal, new() { ["Visible"] = false });
        await Open("جلسه تازه");
        pending.SetResult(fixture.Saved(fixture.Saves.Last())); await first;
        h.Check(selected.Count == previousSelected && Draft().Name == "جلسه تازه" && Probe.Get<Product?>(modal, "savedProduct") is null, "late completion cannot overwrite or select into a reopened dialog");
        await h.Act(modal, "CloseAsync"); fixture.SaveOverride = null;

        var lateUnits = new TaskCompletionSource<List<MeasureUnit>>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.UnitsOverride = () => lateUnits.Task;
        var opening = Open("واحد دیرهنگام");
        await h.Renderer.Dispatcher.InvokeAsync(() => { });
        await h.Act(modal, "CloseAsync");
        lateUnits.SetResult(fixture.Units); await opening;
        h.Check(!modal.Visible && Probe.Get<List<MeasureUnit>>(modal, "units").Count == 0, "late lookup responses do not revive a cancelled modal");
        fixture.UnitsOverride = () => Task.FromException<List<MeasureUnit>>(new InvalidOperationException("fixture lookup failure"));
        await Open("ثبت بدون فهرست");
        h.Check(!string.IsNullOrWhiteSpace(Probe.Get<string?>(modal, "lookupWarning")), "lookup failure is explicit and does not destroy the quick form");
        await h.Act(modal, "SaveAsync");
        h.Check(!modal.Visible && fixture.Saves.Last().Unit == "عدد", "creation still uses the normal write contract without requiring a lookup reload");
        return h.Checks;
    }

    private static async Task<int> PurchaseRialFormChecks()
    {
        await using var h = new Harness();
        h.Fixture.Products[0].Unit = "کیلوگرم";
        h.Fixture.Products[0].AllowsFractionalQuantity = true;
        var old = new Order { Id = 42, Type = TransactionType.Purchase, WarehouseId = 7, PartyId = 20,
            Date = DateTime.Today, PaymentMethod = PaymentMethod.Cash, TotalAmount = 1652.2m, CashAmount = 1652.2m,
            Lines = new() { new() { Id = 11, ProductId = 1, Quantity = 1.5m, Unit = "کیلوگرم", Price = 1001m,
                GrossAmount = 1502m, VatValue = 10m, VatAmount = 150.2m } } };
        foreach (var copy in new[] { false, true })
        {
            var args = new Dictionary<string, object?> { ["Type"] = old.Type };
            if (copy) args["CopyTemplate"] = InvoiceCopyTemplate.From(old); else args["EditOrder"] = old;
            var root = await h.Render<OrderForm>(args);
            var page = h.Capture.Last<OrderForm>();
            var line = Probe.Get<IList>(page, "lines").Cast<object>().Single();
            var html = await h.Html(root);
            h.Check(Probe.Get<decimal>(line, "Qty") == 1.5m && Probe.Get<decimal>(line, "VatAmount") == 150m &&
                Probe.Get<decimal>(page, "goodsTotal") == 1652m && html.Contains(Fa.Money(1652m)) && !html.Contains(Fa.MoneyExact(1652.2m)),
                $"purchase {(copy ? "copy" : "edit")} shows whole rials without reusing the historical VAT snapshot");
            await h.Act(page, "OnVatInput", line, "۱۱۰٫۵");
            await h.Act(page, "GoToPayment");
            h.Check(Probe.Get<int>(page, "invoiceStep") == 1 && !string.IsNullOrWhiteSpace(Probe.Get<string?>(page, "formError")),
                "fractional fixed purchase VAT is not submitted");
            await h.Act(page, "OnVatInput", line, "۱۰");
            await h.Act(page, "GoToPayment");
            h.Check(Probe.Get<int>(page, "invoiceStep") == 2 && Probe.Get<decimal>(page, "CashPart") == 1652m &&
                old.TotalAmount == 1652.2m && old.Lines.Single().VatAmount == 150.2m,
                "payment uses the rounded purchase total without modifying the source invoice");
        }
        return h.Checks;
    }

    private static async Task<int> InvoiceChecks(TransactionType type)
    {
        await using var h = new Harness();
        var root = await h.Render<OrderForm>(new() { ["Type"] = type });
        var page = h.Capture.Last<OrderForm>();
        h.Check(!Probe.Get<bool>(page, "loading") && Probe.Get<string?>(page, "formError") is null, type + ": actual initialization completes with invoice-scoped lookups");
        await h.Act(page, "OnWarehouseChanged", 7);
        var lines = Probe.Get<IList>(page, "lines");
        var first = lines[0]!;
        await h.Act(page, "OnProductPicked", first, 1);
        Probe.Set(first, "PriceText", "777"); Probe.Set(first, "QtyText", "2");
        await h.Act(page, "AddLine"); var target = lines[1]!;
        Probe.Set(target, "QtyText", "3"); Probe.Set(target, "ProductSearchText", "کالای جستجوشده");
        await h.Act(page, "AddLine"); var other = lines[2]!;
        await h.Act(page, "OnProductPicked", other, 1); Probe.Set(other, "PriceText", "888");
        await h.Change(page, () =>
        {
            Probe.Set(page, "partyId", 20); Probe.Set(page, "description", "شرح فاکتور باید بماند");
            Probe.Set(page, "cashTrackingNumber", "TRACK-KEEP"); Probe.Set(page, "cashAmountText", "250");
            Probe.Set(page, "creditDue", (DateTime?)new DateTime(2026, 12, 1));
            Probe.Set(page, "cheques", new List<ChequeDto> { new() { Number = "KEEP-CHEQUE", Amount = 1000, DueDate = new DateTime(2026, 12, 1) } });
            Probe.Set(page, "installments", new List<InstallmentDto> { new() { No = 1, Amount = 500, DueDate = new DateTime(2026, 12, 2) } });
        });
        string Header() => Snapshot(new { Party = Probe.Get<int>(page, "partyId"), Warehouse = Probe.Get<int>(page, "warehouseId"), Date = Probe.Get<DateTime?>(page, "date"), Description = Probe.Get<string>(page, "description"), Cash = Probe.Get<string>(page, "cashAmountText"), Track = Probe.Get<string>(page, "cashTrackingNumber"), Due = Probe.Get<DateTime?>(page, "creditDue"), Cheques = Probe.Get<List<ChequeDto>>(page, "cheques"), Installments = Probe.Get<List<InstallmentDto>>(page, "installments") });
        if (type == TransactionType.Sale)
        {
            Probe.Set(page, "referrerId", 91);
            await h.Act(page, "OnCommissionInput", new ChangeEventArgs { Value = "125" });
        }
        var header = Header(); var firstSnapshot = Snapshot(first); var otherSnapshot = Snapshot(other);
        var initialLoads = h.Fixture.Calls.Count(c => c == "IOrderService.GetInvoiceProductsAsync");
        await h.Act(page, "OpenQuickProduct", target);
        var modal = h.Capture.Last<QuickProductModal>();
        h.Check(modal.Visible && modal.AllowServices == (type == TransactionType.Sale) && modal.DefaultWarehouseId == 7, type + ": correct kind and warehouse are bound to the same shared modal");
        h.Check(Probe.Get<Product>(modal, "draft").Name == "کالای جستجوشده", type + ": the originating row's search becomes the new name");
        Probe.Set(modal, "purchaseText", "1400"); Probe.Set(modal, "saleText", "2400");
        await h.Act(modal, "SaveAsync");
        var saved = h.Fixture.Products.Last();
        h.Check(Probe.Get<int>(target, "ProductId") == saved.Id && Probe.Get<string>(target, "QtyText") == "3", type + ": only the originating row gets the returned ID, preserving quantity");
        h.Check(Probe.Get<string>(target, "PriceText") == (type == TransactionType.Purchase ? "1,400" : "2,400") && Probe.Get<string>(target, "Unit") == "عدد", type + ": existing purchase/dated sale-price and unit logic still runs");
        h.Check(Snapshot(first) == firstSnapshot && Snapshot(other) == otherSnapshot && Header() == header, type + ": other rows, manual prices, party, date, notes and mixed-payment inputs are untouched");
        if (type == TransactionType.Sale)
            h.Check(Probe.Get<bool>(page, "HasManualCommission") && Probe.Get<decimal?>(page, "ManualCommissionValue") == 125m && Probe.Get<int>(page, "referrerId") == 91,
                "sale: quick goods creation preserves the upstream manual commission and referrer");
        h.Check(!Probe.Get<bool>(page, "showQuickProduct") && Probe.Get<int>(page, "invoiceStep") == 1, type + ": registration returns to the same open invoice step");
        h.Check(Probe.Get<List<LookupItem>>(page, "productLookup").Count(p => p.Id == saved.Id) == 1 && h.Fixture.Calls.Count(c => c == "IOrderService.GetInvoiceProductsAsync") == initialLoads, type + ": returned record is cached once without reloading or resetting the invoice");
        h.Check((bool?)Probe.Call(page, "QuantityAllowsFraction", target) == false, type + ": the server-returned whole-unit rule is retained");
        var stock = Probe.Get<InvoiceWarehouseStock>(page, "warehouseStock");
        h.Check(!stock.Quantities.ContainsKey(saved.Id) && stock.Quantities[1] == 10, type + ": quick entry does not fabricate inventory or change existing stock");
        if (type == TransactionType.Sale)
            h.Check(stock.IsLoaded && stock.SellableFor(saved.Id) == 0 && (await h.Html(root)).Contains("ناموجود"), "sale: a newly defined item with no opening has zero sellable quantity and a stock warning");
        if (type == TransactionType.Sale)
        {
            await h.Act(page, "OpenQuickProduct", target);
            modal = h.Capture.Last<QuickProductModal>();
            var service = Probe.Get<Product>(modal, "draft");
            service.Name = "اجرت تازه در فروش"; service.IsService = true;
            Probe.Set(modal, "saleText", "5300");
            await h.Act(modal, "SaveAsync");
            var serviceResult = h.Fixture.Products.Last();
            h.Check(serviceResult.IsService && serviceResult.WarehouseId is null && Probe.Get<int>(target, "ProductId") == serviceResult.Id,
                "sale: a new service is selected without requiring warehouse stock");
            h.Check(Probe.Get<string>(target, "Unit") == "خدمت" && Probe.Get<string>(target, "PriceText") == "5,300" && Header() == header,
                "sale: service unit and price are applied while payment and header data remain intact");
            h.Check(Probe.Get<bool>(page, "HasManualCommission") && Probe.Get<decimal?>(page, "ManualCommissionValue") == 125m && Probe.Get<int>(page, "referrerId") == 91,
                "sale: quick service creation preserves the upstream manual commission and referrer");
        }
        var count = h.Fixture.Saves.Count;
        await h.Act(page, "OpenQuickProduct", target); modal = h.Capture.Last<QuickProductModal>();
        var beforeCancel = Snapshot(target);
        await h.Act(modal, "CloseAsync");
        h.Check(h.Fixture.Saves.Count == count && Snapshot(target) == beforeCancel && Header() == header, type + ": cancelling the child leaves the invoice exactly as it was");

        await h.Act(page, "OpenQuickProduct", target); modal = h.Capture.Last<QuickProductModal>();
        Probe.Get<Product>(modal, "draft").Name = "ردیف حذف‌شده";
        await h.Act(page, "RemoveLine", target);
        await h.Act(modal, "SaveAsync");
        var orphan = h.Fixture.Products.Last();
        h.Check(!lines.Cast<object>().Any(l => Probe.Get<int>(l, "ProductId") == orphan.Id) && Snapshot(first) == firstSnapshot && Snapshot(other) == otherSnapshot, type + ": removing the target never redirects selection into another row");
        await h.Act(page, "OpenQuickProduct", first); modal = h.Capture.Last<QuickProductModal>();
        Probe.Get<Product>(modal, "draft").Name = "انتخاب جدیدتر";
        Probe.Set(first, "ProductId", 999);
        await h.Act(modal, "SaveAsync");
        h.Check(Probe.Get<int>(first, "ProductId") == 999, type + ": a newer row selection is not overwritten by completion");
        h.Check(!h.Fixture.Calls.Any(c => c.StartsWith("IOrderService.Create") || c.StartsWith("IOrderService.Save") || c.StartsWith("IOrderService.Update")), type + ": no invoice write occurs during any quick-create operation");
        return h.Checks;
    }

    private static async Task<int> RepairChecks()
    {
        await using var h = new Harness();
        var root = await h.Render<Repairs>(); var page = h.Capture.Last<Repairs>();
        await h.Act(page, "OpenNew");
        var repairHtml = await h.Html(root);
        h.Check(repairHtml.Contains("repair-items-table") && repairHtml.Contains("ri-cell") && repairHtml.Contains("data-quick-product-open=\"repair\""),
            "repair: the upstream compact intake layout and the quick-create button coexist");
        var form = Probe.Get<RepairOrderDto>(page, "form");
        form.PartyId = 20; form.Devices[0].SerialNumber = "SERIAL-KEEP";
        Probe.Get<List<string>>(page, "deviceQuoteTexts")[0] = "5500";
        form.Items[0].Description = "ردیف دستی قبلی";
        Probe.Get<List<string>>(page, "itemPrice")[0] = "999";
        await h.Act(page, "AddItem"); var target = form.Items[1];
        target.Description = "شرح سفارشی ردیف";
        Probe.Get<List<string>>(page, "itemQty")[1] = "2";
        await h.Act(page, "AddItem"); var other = form.Items[2]; other.Description = "ردیف سوم";
        var originalFirst = Snapshot(form.Items[0]); var originalOther = Snapshot(other);
        await h.Act(page, "OnItemProductSearch", target, "خدمت جستجوشده");
        await h.Act(page, "OpenQuickProduct", target);
        var modal = h.Capture.Last<QuickProductModal>();
        h.Check(modal.Visible && modal.AllowServices && modal.DefaultWarehouseId is null && Probe.Get<Product>(modal, "draft").Name == "خدمت جستجوشده", "repair: quick definition stays on the exact intake row with its search text");
        Probe.Get<Product>(modal, "draft").IsService = true; Probe.Set(modal, "saleText", "7000");
        await h.Act(modal, "SaveAsync");
        h.Check(target.ProductId == h.Fixture.Products.Last().Id && target.ProductIsService && target.Description == "شرح سفارشی ردیف", "repair: service ID/kind is selected without erasing a custom row description");
        h.Check(Probe.Get<List<string>>(page, "itemQty")[1] == "2" && Probe.Get<List<string>>(page, "itemPrice")[1] == "7,000", "repair: quantity stays and the usual service-price suggestion runs");
        h.Check(Snapshot(form.Items[0]) == originalFirst && Snapshot(other) == originalOther && Probe.Get<List<string>>(page, "itemPrice")[0] == "999", "repair: unrelated items and their manual prices are unchanged");
        h.Check(form.PartyId == 20 && form.Devices[0].SerialNumber == "SERIAL-KEEP" && Probe.Get<List<string>>(page, "deviceQuoteTexts")[0] == "5500" && Probe.Get<bool>(page, "showForm"), "repair: customer, device details and quotation survive child creation");
        h.Check(Probe.Get<List<LookupItem>>(page, "productLookup").Any(p => p.Id == target.ProductId), "repair: the saved record is pinned in the paged product lookup");

        target.WarrantyDecision = WarrantyDecision.Accepted;
        target.WarrantyPerformed = true;
        await h.Act(page, "OpenQuickProduct", target); modal = h.Capture.Last<QuickProductModal>();
        Probe.Get<Product>(modal, "draft").Name = "خدمت گارانتی"; Probe.Get<Product>(modal, "draft").IsService = true;
        Probe.Set(modal, "saleText", "8000");
        await h.Act(modal, "SaveAsync");
        h.Check(target.WarrantyDecision == WarrantyDecision.Accepted && !target.WarrantyPerformed && !target.WarrantySupplied && Probe.Get<List<string>>(page, "itemPrice")[1] == "", "repair: quick selection does not mark warranty work done or charge a free warranty row");

        await h.Act(page, "OpenQuickProduct", other); modal = h.Capture.Last<QuickProductModal>();
        Probe.Get<Product>(modal, "draft").Name = "قطعه ردیف جابه‌جا";
        await h.Act(page, "RemoveItem", 0);
        await h.Act(modal, "SaveAsync");
        h.Check(ReferenceEquals(form.Items[1], other) && other.ProductId == h.Fixture.Products.Last().Id && target.ProductIsService, "repair: removing an earlier row does not change the target identity");

        await h.Act(page, "OpenQuickProduct", other); modal = h.Capture.Last<QuickProductModal>();
        Probe.Get<Product>(modal, "draft").Name = "پاسخ پذیرش قبلی";
        var pending = new TaskCompletionSource<Product>(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Fixture.SaveOverride = _ => pending.Task;
        var saving = h.Act(modal, "SaveAsync"); await h.Renderer.Dispatcher.InvokeAsync(() => { });
        await h.Act(page, "CloseForm"); await h.Act(page, "OpenNew");
        var newForm = Probe.Get<RepairOrderDto>(page, "form");
        pending.SetResult(h.Fixture.Saved(h.Fixture.Saves.Last())); await saving;
        h.Check(!ReferenceEquals(form, newForm) && newForm.Items.All(i => i.ProductId is null or 0), "repair: a late save from a closed intake cannot select into a new intake");
        h.Check(!h.Fixture.Calls.Any(c => c is "IRepairService.SaveAsync" or "IRepairService.InvoiceAsync"), "repair: defining a catalogue item does not save, deliver or invoice the repair");
        return h.Checks;
    }

    private static async Task<int> PermissionChecks()
    {
        await using var h = new Harness();
        h.Fixture.Auth.Permissions.Remove("Products.Create");
        h.Fixture.Auth.Permissions.Add("Products.Update");
        var invoice = await h.Render<OrderForm>(new() { ["Type"] = TransactionType.Sale }); var page = h.Capture.Last<OrderForm>();
        h.Check(!(await h.Html(invoice)).Contains("data-quick-product-open"), "invoice permissions alone or product-update permission do not expose product creation");
        await h.Act(page, "OpenQuickProduct", Probe.Get<IList>(page, "lines")[0]);
        h.Check(!Probe.Get<bool>(page, "showQuickProduct"), "invoice handler independently rejects unauthorized quick entry");
        var repair = await h.Render<Repairs>(); var repairs = h.Capture.Last<Repairs>(); await h.Act(repairs, "OpenNew");
        h.Check(!(await h.Html(repair)).Contains("data-quick-product-open"), "repair-management permission alone does not grant product creation");
        var modalRoot = await h.Render<QuickProductModal>(new() { ["Visible"] = true, ["InitialName"] = "غیرمجاز" });
        var modal = h.Capture.Last<QuickProductModal>();
        await h.Act(modal, "SaveAsync");
        h.Check(h.Fixture.Saves.Count == 0 && (await h.Html(modalRoot)).Contains("مجوز ثبت کالا"), "the shared dialog also fails closed before calling the existing protected write API");
        h.Fixture.Auth.Permissions.Clear(); h.Fixture.Auth.Permissions.Add("Shop.Products.Manage");
        await h.Change(page, () => { });
        h.Check((await h.Html(invoice)).Contains("data-quick-product-open"), "explicit Shop.Products.Manage retains quick-entry access without granting ERP permissions");
        h.Fixture.Auth.Permissions.Clear(); h.Fixture.Auth.Permissions.Add("Products.Create");
        await h.Parameters(modal, new() { ["Visible"] = false });
        h.Fixture.Calls.Clear(); await h.Parameters(modal, new() { ["Visible"] = true, ["InitialName"] = "فقط مجوز ثبت" });
        h.Check(!h.Fixture.Calls.Any(c => c.StartsWith("IUnitService") || c.StartsWith("ICategoryService")), "create-only accounts do not require or receive catalogue-read access");
        h.Fixture.Auth.Permissions.Clear(); h.Fixture.Auth.Permissions.Add("Shop.Products.Manage");
        h.Fixture.Auth.Permissions.Add("Shop.Units.View");
        await h.Parameters(modal, new() { ["Visible"] = false });
        h.Fixture.Calls.Clear(); await h.Parameters(modal, new() { ["Visible"] = true });
        h.Check(h.Fixture.Calls.Contains("IUnitService.GetAllAsync") && !h.Fixture.Calls.Contains("ICategoryService.GetAllAsync"),
            "shop unit viewing is independent of category viewing and ERP Products.Read");
        h.Fixture.Auth.Permissions.Remove("Shop.Units.View"); h.Fixture.Auth.Permissions.Add("Shop.Categories.View");
        await h.Parameters(modal, new() { ["Visible"] = false });
        h.Fixture.Calls.Clear(); await h.Parameters(modal, new() { ["Visible"] = true });
        h.Check(!h.Fixture.Calls.Contains("IUnitService.GetAllAsync") && h.Fixture.Calls.Contains("ICategoryService.GetAllAsync"),
            "shop category viewing does not grant unit-read permission");
        h.Fixture.Auth.IsAdmin = true; h.Fixture.Auth.Permissions.Clear();
        await h.Change(page, () => { });
        h.Check((await h.Html(invoice)).Contains("data-quick-product-open"), "legacy admin presentation is preserved; server authorization remains authoritative");
        return h.Checks;
    }
}

public sealed class Harness : IAsyncDisposable
{
    public Fixture Fixture { get; } = new();
    public Capture Capture { get; } = new();
    public ServiceProvider Provider { get; }
    public HtmlRenderer Renderer { get; }
    public int Checks { get; private set; }
    public Harness()
    {
        var services = new ServiceCollection(); Fixture.Register(services);
        services.AddSingleton<IComponentActivator>(Capture);
        Provider = services.BuildServiceProvider();
        Renderer = new HtmlRenderer(Provider, Provider.GetRequiredService<ILoggerFactory>());
    }
    public void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException("FAIL: " + name);
        Console.WriteLine("PASS " + ++Checks + ": " + name);
    }
    public Task<HtmlRootComponent> Render<T>(Dictionary<string, object?>? parameters = null) where T : IComponent =>
        Renderer.Dispatcher.InvokeAsync(() => Renderer.RenderComponentAsync<T>(ParameterView.FromDictionary(parameters ?? new())));
    public Task<string> Html(HtmlRootComponent root) => Renderer.Dispatcher.InvokeAsync(() => WebUtility.HtmlDecode(root.ToHtmlString()));
    public Task Change(ComponentBase component, Action change) => Renderer.Dispatcher.InvokeAsync(() => { change(); Probe.Refresh(component); });
    public Task Act(ComponentBase component, string method, params object?[] args) => Renderer.Dispatcher.InvokeAsync(async () =>
    {
        if (Probe.Call(component, method, args) is Task task) await task;
        Probe.Refresh(component);
    });
    public Task Parameters(ComponentBase component, Dictionary<string, object?> parameters) =>
        Renderer.Dispatcher.InvokeAsync(() => component.SetParametersAsync(ParameterView.FromDictionary(parameters)));
    public async ValueTask DisposeAsync() { await Renderer.DisposeAsync(); await Provider.DisposeAsync(); }
}
