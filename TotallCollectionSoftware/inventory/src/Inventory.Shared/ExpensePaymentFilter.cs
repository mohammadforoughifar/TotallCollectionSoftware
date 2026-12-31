using Inventory.Shared.Dtos;

namespace Inventory.Shared;

/// <summary>روش پرداخت فعلی؛ پرداخت جایگزین مقدم است و تاریخچهٔ چک همچنان در سند حفظ می‌شود.</summary>
public static class ExpensePaymentFilter
{
    public static string Key(ExpenseDto row) => !row.ReplacementVoucherId.HasValue && row.Cheques.Count > 0
        ? (row.Cheques.Last().Kind == ExpenseChequeKind.Issued ? "issued" : "received")
        : row.PayType switch { CashType.Cash => "cash", CashType.CardReader => "pos", CashType.CardTransfer => "transfer", _ => "other" };
    public static bool Matches(ExpenseDto row, string payment) => Key(row) == payment;
    public static string Name(ExpenseDto row) => Key(row) switch
    {
        "cash" => "وجه نقد", "pos" => "کارت‌خوان", "transfer" => "کارت به کارت",
        // هزینهٔ ترکیبی: بخش چک + بخش نقدی — فیلترها زیر همان «چک صادره» می‌مانند.
        "issued" => row.CashAmount > 0 ? "ترکیبی (چک + نقد)" : "چک صادره",
        "received" => "خرج چک دریافتی", _ => "—"
    };
}
