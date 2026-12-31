using Inventory.Api.Data;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Infrastructure;

/// <summary>دسترسی فروشگاهی را بدون تبدیل مجوز گزارش به مجوز نوشتن اعمال می‌کند.</summary>
public static class ShopPermissionAuthorizer
{
    private static bool Section(IReadOnlySet<string> permissions, string section, bool write)
        => (ShopSections.ByKey(section)?.Writable == true && permissions.Contains($"Shop.{section}.Manage")) ||
           (!write && permissions.Contains($"Shop.{section}.View"));

    public static bool OrderType(IReadOnlySet<string> permissions, TransactionType type, bool write)
    {
        if (!write && (permissions.Contains("Orders.Read") || permissions.Contains("Orders.View") || permissions.Contains("Orders.Access"))) return true;
        return type switch
        {
            TransactionType.Sale or TransactionType.SaleReturn => Section(permissions, "Sale", write) ||
                (!write && (Section(permissions, "OrderReports", false) || Section(permissions, "PartyStatements", false) || Section(permissions, "Dashboard", false))),
            TransactionType.Purchase or TransactionType.PurchaseReturn => Section(permissions, "Purchase", write) ||
                (!write && (Section(permissions, "OrderReports", false) || Section(permissions, "PartyStatements", false) || Section(permissions, "Dashboard", false))),
            TransactionType.Initial or TransactionType.Adjustment => Section(permissions, "OpeningBalance", write),
            _ => false
        };
    }

    public static async Task<bool> AllowsAsync(AppDbContext db, ActionExecutingContext context,
        IReadOnlySet<string> permissions, string module, string action)
    {
        if (permissions.Contains($"{module}.{action}")) return true;
        if (module == "Shop" && action == "Scrap.View" && permissions.Contains("Shop.Scrap.Manage") &&
            context.ActionDescriptor is ControllerActionDescriptor { ControllerName: "Scrap" }) return true;
        if (!module.Equals("Orders", StringComparison.OrdinalIgnoreCase))
        {
            // Main deliberately separates shop and ERP permissions. Never turn a shop
            // permission into a general legacy-module grant: only allow these explicit
            // shop repair/expense operations, with independent view/manage checks.
            if (context.ActionDescriptor is not ControllerActionDescriptor shopAction) return false;
            var writeShop = !ShopSections.IsViewLike(action);
            var controller = shopAction.ControllerName;
            var operation = shopAction.ActionName;
            // Catalog/issue endpoints are allowed only for their own shop section,
            // never as a general Products, Warehouses or GoodsIssues permission.
            if (module.Equals("Products", StringComparison.OrdinalIgnoreCase))
            {
                return controller switch
                {
                    "Products" when operation is "GetAll" or "GetLookups" or "GetById" or "Save" or "Delete" or "Import" or "DownloadTemplate"
                        => Section(permissions, "Products", writeShop),
                    "Categories" when operation is "GetAll" or "Save" or "Delete"
                        => Section(permissions, "Categories", writeShop),
                    "Units" when operation is "GetAll" or "Save" or "Delete"
                        => Section(permissions, "Units", writeShop),
                    _ => false
                };
            }
            if (module.Equals("Warehouses", StringComparison.OrdinalIgnoreCase))
                return controller == "Warehouses" && (operation is "GetAll" or "Save" or "Delete") && Section(permissions, "Warehouses", writeShop);
            if (module.Equals("GoodsIssues", StringComparison.OrdinalIgnoreCase))
                return controller == "GoodsIssues" && (operation is "GetAll" or "Get" or "Save" or "Delete") && Section(permissions, "GoodsIssue", writeShop);
            if (module.Equals("Referrers", StringComparison.OrdinalIgnoreCase))
                return controller == "Referrers" && (operation is "GetAll" or "Save" or "Delete") && Section(permissions, "Referrers", writeShop);
            if (module.Equals("ReportPages", StringComparison.OrdinalIgnoreCase) && action.Equals("Kardex", StringComparison.OrdinalIgnoreCase))
                return controller == "Kardex" && operation == "Get" && Section(permissions, "Kardex", false);
            if (module.Equals("Repairs", StringComparison.OrdinalIgnoreCase))
            {
                var known = controller switch
                {
                    "ShopWarranty" => operation is "GetAll" or "Lookups" or "Report" or "Save" or "FinalizeWarranty" or "Accounts" or "CreditState" or "ReceiveCredit" or "ReverseCredit",
                    "ShopTradeIn" => operation is "GetAll" or "Customers" or "TargetSales" or "Save" or "FinalizeTradeIn" or "Use",
                    "Repairs" => operation is "GetAll" or "Get" or "RepairProducts" or "RepairProduct" or "RepairWarehouses" or "RepairAccounts" or "Save" or "Delete" or "SetStatus" or "Invoice" or "LinkedInvoice" or "WarrantyCreditState" or "ReceiveWarrantyCredit" or "ReverseWarrantyCredit",
                    "Technicians" => operation is "GetAll" or "Save" or "Delete",
                    _ => false
                };
                return known && Section(permissions, "Repairs", writeShop);
            }
            if (module.Equals("Expenses", StringComparison.OrdinalIgnoreCase))
            {
                var known = controller switch
                {
                    "Expenses" => operation is "GetAll" or "Get" or "Report" or "ExportReport" or "Payees" or "ChequeBanks" or "AvailableReceivedCheques" or
                        "CreateIssuedCheque" or "CreateReceivedCheque" or "IssuedChequeStatus" or "ReceivedChequeStatus" or "Save" or "Delete",
                    "ExpenseCategories" => operation is "GetAll" or "Save" or "Delete",
                    "ExpenseReceipts" => operation is "Get" or "Upload" or "Delete",
                    _ => false
                };
                return known && Section(permissions, "Expenses", writeShop);
            }
            return false;
        }
        // ViewProfit is never implied by a shop section.
        if (action.Equals("ViewProfit", StringComparison.OrdinalIgnoreCase)) return false;
        if (context.ActionDescriptor is not ControllerActionDescriptor descriptor) return false;
        var write = !ShopSections.IsViewLike(action);
        var name = descriptor.ActionName;
        if (descriptor.ControllerName == "Dashboard" && (name is "ClearCheque" or "BounceCheque" or "ResetCheque" or "PresentCheque" or "ReturnCheque" or "RefundCheque" or
            "PayInstallment" or "UnpayInstallment" or "GetShopCreditSummary" or "GetShopCheques" or "GetShopInstallments"))
            return Section(permissions, "Installments", write);
        if (descriptor.ControllerName == "Expenses" && name == "AvailableReceivedCheques")
            return !write && (Section(permissions, "Sale", false) || Section(permissions, "Installments", false));
        if (descriptor.ControllerName == "Expenses" && (name is "CreateReceivedCheque" or "ReceivedChequeStatus"))
            return Section(permissions, "Sale", true) || Section(permissions, "Installments", true);
        if (descriptor.ControllerName == "ShopTradeIn" && name == "TargetSales")
            return !write && (Section(permissions, "Sale", false) || Section(permissions, "Installments", false));
        // Consuming a trade-in credit also modifies a sale or pays from a real account.
        if (descriptor.ControllerName == "ShopTradeIn" && name == "Use")
            return Section(permissions, "Sale", true) || Section(permissions, "Installments", true);
        if (descriptor.ControllerName != "Orders") return false;
        if (name is "ProfitAccess" or "PricingAccess" or "DatedSalePrice" or "WarehouseStock" or "ActiveTreasuryAccounts")
            return !write && (Section(permissions, "Sale", false) || Section(permissions, "Purchase", false) ||
                Section(permissions, "Installments", false) || Section(permissions, "OpeningBalance", false) ||
                Section(permissions, "OrderReports", false));
        if (name is "ListProformas" or "CreateProforma" or "ConvertProforma" or "UpdateProforma" or "CancelProforma" or "DeleteProforma" or "ProformaSettings")
            return Section(permissions, "Sale", write);
        if (name == "LastPurchase" || name == "PurchasePriceHistory") return !write && Section(permissions, "Sale", false);
        if (name is "ReceiveCheque" or "ReverseChequeReceipt")
        {
            if (Section(permissions, "Installments", true)) return true;
            if (!context.ActionArguments.TryGetValue("chequeId", out var chequeArg) || chequeArg is not int chequeId || chequeId <= 0) return false;
            var invoiceType = await (from cheque in db.Cheques.AsNoTracking()
                                     join order in db.Transactions.AsNoTracking() on cheque.TransactionId equals order.Id
                                     where cheque.Id == chequeId
                                     select (TransactionType?)order.Type).FirstOrDefaultAsync();
            return invoiceType.HasValue && (invoiceType.Value is TransactionType.Sale or TransactionType.Purchase) && OrderType(permissions, invoiceType.Value, true);
        }
        if (name is "ReceiveInstallment" or "ReverseInstallmentReceipt")
        {
            if (Section(permissions, "Installments", true)) return true;
            if (!context.ActionArguments.TryGetValue("installmentId", out var installmentArg) || installmentArg is not int installmentId || installmentId <= 0) return false;
            var invoiceType = await (from installment in db.Installments.AsNoTracking()
                                     join order in db.Transactions.AsNoTracking() on installment.TransactionId equals order.Id
                                     where installment.Id == installmentId
                                     select (TransactionType?)order.Type).FirstOrDefaultAsync();
            return invoiceType.HasValue && (invoiceType.Value is TransactionType.Sale or TransactionType.Purchase) && OrderType(permissions, invoiceType.Value, true);
        }
        if (name is "PreviewReschedule" or "Reschedule" or "ChangeChequeStatus" or "ReplaceCheque")
            return Section(permissions, "Installments", true) || Section(permissions, "Sale", true);
        if (name == "ChequeStatusHistory") return !write && (Section(permissions, "Installments", false) || Section(permissions, "Sale", false));
        if (name is "PreviewChequeReturn" or "ReturnChequeOrder" or "RefundCredit" or "AllocateCredit" or "CancelChequeOrder" or "EditChequeOrder")
            return Section(permissions, "Sale", true);
        if (name is "PurchaseReturnLines" or "PurchaseReturnProducts")
        {
            var sale = name == "PurchaseReturnLines"
                ? context.ActionArguments.TryGetValue("query", out var q) && q is PurchaseReturnLineQuery { IsSale: true }
                : context.ActionArguments.TryGetValue("isSale", out var flag) && flag is true;
            return !write && OrderType(permissions, sale ? TransactionType.Sale : TransactionType.Purchase, false);
        }
        if (name is "GetAll" or "SuggestPrice" or "InvoiceProducts" or "InvoiceWarehouses" or "InvoiceParties")
            return context.ActionArguments.TryGetValue("type", out var typeArg) && typeArg is TransactionType requestedType && OrderType(permissions, requestedType, write);
        if (name == "Create")
            return context.ActionArguments.TryGetValue("cmd", out var createArg) && createArg is OrderCommand createCommand && OrderType(permissions, createCommand.Type, true);
        if (name is "GetCreditState" or "ReceiveCredit" or "ReverseCreditReceipt")
        {
            if (Section(permissions, "Installments", write)) return true;
            if (!context.ActionArguments.TryGetValue("id", out var creditArg) || creditArg is not int creditOrderId || creditOrderId <= 0) return false;
            var creditType = await db.Transactions.AsNoTracking().Where(t => t.Id == creditOrderId).Select(t => (TransactionType?)t.Type).FirstOrDefaultAsync();
            return (creditType is TransactionType.Sale or TransactionType.Purchase) && OrderType(permissions, creditType.Value, write);
        }
        if (name is "OpeningEditState" or "UpdateOpeningBalance" or "DeleteOpeningBalance")
            return Section(permissions, "OpeningBalance", write);
        if (name is "GetById" or "Update" or "ReconcileCash" or "PreviewReturn" or "PostReturn")
        {
            if (!context.ActionArguments.TryGetValue("id", out var orderArg) || orderArg is not int orderId || orderId <= 0) return false;
            var existing = await db.Transactions.AsNoTracking().Where(t => t.Id == orderId).Select(t => (TransactionType?)t.Type).FirstOrDefaultAsync();
            if (!existing.HasValue || !OrderType(permissions, existing.Value, write)) return false;
            if (name == "Update" && context.ActionArguments.TryGetValue("cmd", out var commandValue) && commandValue is OrderCommand updateCommand)
                return updateCommand.Type == existing.Value && OrderType(permissions, updateCommand.Type, true);
            return true;
        }
        return false;
    }
}
