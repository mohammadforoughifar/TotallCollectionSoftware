namespace Inventory.Shared;

/// <summary>
/// یک حرکت انبار در ترتیب زمانی — ورودی خالص محاسبهٔ بهای تمام‌شده.
/// <para>
/// سرور آن را از تاریخچهٔ واقعی اسناد (خرید/فروش/برگشت/اصلاح) می‌سازد؛ کلاینت می‌تواند سطر
/// «در حال فروش» خودش را به انتهای صف اضافه کند. چون منطق در لایهٔ Shared است، پیش‌نمایش فرم
/// فاکتور و محاسبهٔ ثبت سند دقیقاً یک پیاده‌سازی دارند.
/// </para>
/// </summary>
/// <param name="LineId">شناسه سطر سند؛ برای سطر تازهٔ فرم یک شناسهٔ موقت یکتا.</param>
/// <param name="Quantity">مقدار همیشه مثبت؛ جهت از نوع سند می‌آید.</param>
public readonly record struct SaleCostMove(
    int LineId,
    TransactionType Type,
    decimal Quantity,
    decimal Price,
    decimal? UnitCostSnapshot = null,
    bool NonStockReturn = false);

/// <summary>بهای تمام‌شدهٔ واحد یک سطر فروش و اعتبار (قطعی/تخمینی) آن.</summary>
public readonly record struct SaleCostEstimate(decimal UnitCost, bool IsEstimated);

/// <summary>
/// محاسبهٔ خالص بهای تمام‌شده بر پایهٔ لایه‌های موجودی: میانگین موزون، FIFO و LIFO.
/// <para>
/// چرا مشترک؟ پیش از این، ستون سود فرم فاکتور همیشه «بهای میانگین کالا» را نشان می‌داد،
/// در حالی که سند ثبت‌شده با روش انتخاب‌شده در تنظیمات (FIFO/LIFO/میانگین) قیمت می‌خورد؛
/// نتیجه اینکه عدد پیش از ثبت با عدد پس از ثبت یکی نبود. اکنون هر دو از همین منطق می‌خوانند
/// و اختلاف، اگر بماند، فقط می‌تواند از داده باشد نه از فرمول.
/// </para>
/// <para>
/// ترتیب حرکات باید همان ترتیب سند باشد: (تاریخ، شناسهٔ سند، شناسهٔ سطر). اگر دو سطر از یک
/// فروش هدف باشند، سطر دوم با مقدارِ باقی‌ماندهٔ همان فروش محاسبه می‌شود.
/// </para>
/// </summary>
public static class SaleCostLayers
{
    public const string Average = "Average";
    public const string Fifo = "FIFO";
    public const string Lifo = "LIFO";

    /// <summary>مقدار خالی/ناشناخته روی میانگین می‌افتد (همان پیش‌فرض تنظیمات).</summary>
    public static string NormalizeMethod(string? method) => (method ?? Average).Trim().ToUpperInvariant() switch
    {
        "FIFO" => Fifo,
        "LIFO" => Lifo,
        _ => Average
    };

    /// <summary>نام فارسی روش قیمت‌گذاری برای نمایش در فرم و پیام‌ها.</summary>
    public static string MethodTitle(string? method) => NormalizeMethod(method) switch
    {
        Fifo => "اولین صادره از اولین وارده (FIFO)",
        Lifo => "اولین صادره از آخرین وارده (LIFO)",
        _ => "میانگین موزون"
    };

    /// <summary>
    /// بهای واحد سطرهای هدف. حرکات باید مرتب باشند.
    /// </summary>
    public static Dictionary<int, SaleCostEstimate> Compute(IEnumerable<SaleCostMove> orderedMoves,
        IReadOnlyCollection<int> targetLineIds, string? method, decimal defaultCost)
    {
        var effective = NormalizeMethod(method);
        var targets = targetLineIds.ToHashSet();
        var result = new Dictionary<int, SaleCostEstimate>();
        var layers = new List<(decimal Qty, decimal Cost)>();
        decimal avgQty = 0, avgCost = 0;

        // اعتبار تاریخچه: یک ورودی مشکوک، بهای همهٔ سطرهای بعد از خودش را تخمینی می‌کند
        // (همان قرارداد ReliableSaleCostLines در سرویس).
        var estimated = false;

        foreach (var m in orderedMoves)
        {
            if (m.NonStockReturn) continue;
            var qty = m.Quantity;

            switch (m.Type)
            {
                case TransactionType.Purchase:
                    if (qty <= 0 || m.Price < 0) estimated = true;
                    if (qty > 0)
                    {
                        layers.Add((qty, m.Price));
                        var purchased = avgQty + qty;
                        if (purchased != 0) avgCost = (avgQty * avgCost + qty * m.Price) / purchased;
                        avgQty = purchased;
                    }
                    break;

                case TransactionType.SaleReturn:
                case TransactionType.ScrapReturn:
                    // برگشت با بهای ثبت‌شدهٔ سند مبدأ برمی‌گردد، نه با قیمت روز.
                    if (qty <= 0) { estimated = true; break; }
                    if (!m.UnitCostSnapshot.HasValue || m.UnitCostSnapshot.Value < 0)
                    {
                        estimated = true;
                        break;
                    }
                    layers.Add((qty, m.UnitCostSnapshot.Value));
                    var returned = avgQty + qty;
                    if (returned != 0) avgCost = (avgQty * avgCost + qty * m.UnitCostSnapshot.Value) / returned;
                    avgQty = returned;
                    break;

                case TransactionType.Sale:
                case TransactionType.PurchaseReturn:
                case TransactionType.WarrantyOut:
                case TransactionType.Scrap:
                    {
                        if (qty <= 0) estimated = true;
                        var (unitCost, shortfall) = Consume(Math.Max(0, qty));
                        if (shortfall > 0) estimated = true;
                        if (targets.Contains(m.LineId))
                            result[m.LineId] = new SaleCostEstimate(unitCost, estimated);
                        break;
                    }

                default: // Initial / Adjustment — پایهٔ جدید موجودی
                    if (qty <= 0) estimated = true;
                    layers.Clear();
                    var baseCost = m.Price > 0 ? m.Price : (avgCost > 0 ? avgCost : defaultCost);
                    if (qty > 0) layers.Add((qty, baseCost));
                    avgQty = qty;
                    if (avgCost == 0) avgCost = baseCost;
                    break;
            }
        }

        (decimal UnitCost, decimal Shortfall) Consume(decimal qty)
        {
            if (effective == Average)
            {
                var unit = avgQty > 0 || avgCost > 0 ? avgCost : defaultCost;
                ConsumeFirstLayers(qty);
                avgQty -= qty;
                return (unit, Math.Max(0, -avgQty));
            }

            decimal remaining = qty, costSum = 0, taken = 0;
            while (remaining > 0 && layers.Count > 0)
            {
                var index = effective == Fifo ? 0 : layers.Count - 1;
                var layer = layers[index];
                var take = Math.Min(layer.Qty, remaining);
                costSum += take * layer.Cost;
                taken += take;
                remaining -= take;
                if (layer.Qty - take <= 0) layers.RemoveAt(index);
                else layers[index] = (layer.Qty - take, layer.Cost);
            }
            if (remaining > 0)
            {
                // کسری (فقط وقتی موجودی منفی مجاز باشد) با بهای میانگینِ همین لحظه پوشش
                // داده می‌شود، ولی نتیجه تخمینی می‌ماند.
                var fallback = taken > 0 ? costSum / taken : (avgCost > 0 ? avgCost : defaultCost);
                costSum += remaining * fallback;
                taken += remaining;
            }
            avgQty -= qty;
            return (taken > 0 ? costSum / taken : defaultCost, remaining);
        }

        // در روش میانگین لایه‌ها هم مصرف می‌شوند تا ماندهٔ مقداری برای محاسبه‌های بعدی درست بماند.
        void ConsumeFirstLayers(decimal qty)
        {
            var remaining = qty;
            while (remaining > 0 && layers.Count > 0)
            {
                var first = layers[0];
                if (first.Qty <= remaining) { remaining -= first.Qty; layers.RemoveAt(0); }
                else { layers[0] = (first.Qty - remaining, first.Cost); remaining = 0; }
            }
        }

        return result;
    }

    /// <summary>بهای واحد تنها یک سطر (راحتی برای فراخوان‌ها).</summary>
    public static SaleCostEstimate? CostOf(IEnumerable<SaleCostMove> orderedMoves, int lineId,
        string? method, decimal defaultCost)
        => Compute(orderedMoves, new[] { lineId }, method, defaultCost).TryGetValue(lineId, out var value)
            ? value
            : null;
}
