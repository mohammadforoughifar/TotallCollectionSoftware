namespace Inventory.Shared;

/// <summary>
/// قواعد «پرداخت ترکیبی هزینه» — بخشی از هزینه با چک صادره و بقیه به‌صورت آنی
/// (وجه نقد / کارت‌خوان / کارت به کارت). سرور (<c>ShopExpenseChequeService</c>)
/// و کلاینت (فرم هزینه‌ها) از همین پیام‌ها استفاده می‌کنند تا کاربر پیام متناقض نبیند.
/// <para>
/// قاعدهٔ مبلغ: مبلغ چک = مبلغ هزینه − بخش آنی؛ پس بخش آنی باید بیشتر از صفر و
/// کمتر از مبلغ هزینه باشد و حداکثر دو رقم اعشار دارد (هم‌تراز دقت ستون Amount).
/// خرج «چک دریافتی» ترکیبی نیست — چک مبدأ باید کامل خرج شود.
/// </para>
/// </summary>
public static class ExpenseMixedPayment
{
    public const string CashPartRequiredMessage = "مبلغ بخش نقدی/کارت را وارد کنید.";
    public const string CashPartInvalidMessage = "مبلغ بخش نقدی/کارت معتبر نیست؛ حداکثر دو رقم اعشار وارد کنید.";
    public const string CashPartNotSmallerMessage =
        "مبلغ بخش نقدی/کارت باید کمتر از مبلغ هزینه باشد؛ اگر کل هزینه را نقدی پرداخت می‌کنید از روش عادی استفاده کنید.";
    public const string MixedReceivedMessage =
        "پرداخت ترکیبی فقط برای چک صادره است؛ چک دریافتی باید کامل خرج شود.";

    /// <summary>اعتبارسنجی مبلغ بخش آنی نسبت به کل هزینه؛ null یعنی معتبر.</summary>
    public static string? ValidateAmounts(decimal total, decimal cashPart)
    {
        if (cashPart <= 0) return CashPartRequiredMessage;
        if (decimal.Round(cashPart, 2) != cashPart) return CashPartInvalidMessage;
        if (cashPart >= total) return CashPartNotSmallerMessage;
        return null;
    }

    /// <summary>مبلغ چک ترکیبی = کل هزینه − بخش آنی (نقد/کارت).</summary>
    public static decimal ChequeAmount(decimal total, decimal cashPart) => total - cashPart;
}
