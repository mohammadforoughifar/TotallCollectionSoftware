using Inventory.Shared;
using Inventory.Shared.Dtos;

namespace Inventory.Client.Pages.Orders;

/// <summary>
/// تاریخچهٔ بهای تمام‌شدهٔ کالا برای پیش‌نمایش ستون سود در فرم فاکتور فروش.
/// <para>
/// چرا این کلاس؟ ستون سود فرم، پیش از این بهای میانگین کالا را نشان می‌داد و سند ثبت‌شده با
/// روش تنظیمات (FIFO/LIFO/میانگین) قیمت می‌خورد؛ عدد پیش و پس از ثبت یکی نبود. اکنون فرم
/// حرکات واقعیِ همان کالا و انبار را تا تاریخ سند می‌گیرد و با همان پیاده‌سازی مشترکِ سرور
/// (<see cref="SaleCostLayers"/>) بهای تمام‌شده را می‌سازد.
/// </para>
/// <para>
/// سطرهای فرم که هنوز ثبت نشده‌اند (خط فروش در حال نوشتن) با شناسهٔ موقت به انتهای صف اضافه
/// می‌شوند، پس دو سطرِ یک فاکتور بهای درست و مستقل می‌گیرند — همان کاری که ثبت سند می‌کند.
/// </para>
/// <para>
/// این کلاس در «رندر» هم صدا زده می‌شود، پس نباید حلقهٔ درخواست بسازد: نتیجهٔ موفق و نتیجهٔ
/// ناموفق هر دو ۳۰ ثانیه کش می‌شوند و درخواست هم‌زمانِ یک کلید تک‌بار فرستاده می‌شود.
/// </para>
/// </summary>
public sealed class SaleCostPreview
{
    private static readonly TimeSpan RefreshAfter = TimeSpan.FromSeconds(30);

    /// <summary>شمار سطرهای ذخیره‌نشده‌ای که در بازپخش شرکت می‌کنند (سقف برای فاکتورهای طولانی).</summary>
    private const int MaxUnsavedMoves = 400;

    private readonly Dictionary<Key, Entry> cache = new();
    private readonly Dictionary<(int ProductId, int WarehouseId, DateTime Date, string Rows), Dictionary<int, SaleCostEstimate>> batches = new();

    private readonly record struct Key(int ProductId, int WarehouseId, DateTime Date);

    private sealed class Entry
    {
        public SaleCostHistoryDto? History { get; init; }
        public DateTime IssuedAt { get; init; }
        public Task? InFlight { get; set; }
    }

    /// <summary>
    /// آیا برای این کالا/انبار/تاریخ تلاشی انجام شده است (موفق یا ناموفق)؟ رندر صفحه از این
    /// برای جلوگیری از حلقهٔ درخواست/رندر استفاده می‌کند: تلاش ناموفق تا ۳۰ ثانیه تکرار نمی‌شود.
    /// </summary>
    public bool HasAttempted(int productId, int warehouseId, DateTime date)
        => cache.ContainsKey(new Key(productId, warehouseId, date.Date));

    /// <summary>آیا تاریخچهٔ این کالا در این انبار تا این روز در دسترس است؟</summary>
    public bool IsLoaded(int productId, int warehouseId, DateTime date)
        => HistoryOf(productId, warehouseId, date) is not null;

    /// <summary>روش مؤثر قیمت‌گذاری برای نمایش در سرستون سود (وقتی تاریخچه گرفته شده باشد).</summary>
    public string? MethodTitleOf(int productId, int warehouseId, DateTime date)
        => HistoryOf(productId, warehouseId, date)?.MethodTitle;

    public string? MethodOf(int productId, int warehouseId, DateTime date)
        => HistoryOf(productId, warehouseId, date)?.Method;

    /// <summary>حذف کش؛ با تغییر تاریخ/انبار یا پس از ثبت سند لازم است.</summary>
    public void Invalidate()
    {
        cache.Clear();
        batches.Clear();
    }

    public void Invalidate(int productId, int warehouseId)
    {
        foreach (var key in cache.Keys.Where(k => k.ProductId == productId && k.WarehouseId == warehouseId).ToList())
            cache.Remove(key);
        foreach (var key in batches.Keys.Where(k => k.ProductId == productId && k.WarehouseId == warehouseId).ToList())
            batches.Remove(key);
    }

    private SaleCostHistoryDto? HistoryOf(int productId, int warehouseId, DateTime date)
        => cache.TryGetValue(new Key(productId, warehouseId, date.Date), out var entry) ? entry.History : null;

    /// <summary>
    /// تاریخچه را (در صورت نبود یا کهنه بودن) از سرور می‌گیرد.
    /// خروجی: تاریخچه در دسترس است.
    /// </summary>
    public async Task<bool> EnsureAsync(int productId, int warehouseId, DateTime date,
        Func<int, int, DateTime, Task<SaleCostHistoryDto>> load)
    {
        var key = new Key(productId, warehouseId, date.Date);
        if (cache.TryGetValue(key, out var existing))
        {
            if (existing.InFlight is not null)
            {
                await existing.InFlight;
                return HistoryOf(productId, warehouseId, date) is not null;
            }
            if (DateTime.UtcNow - existing.IssuedAt < RefreshAfter)
                return existing.History is not null;
        }

        var completion = new TaskCompletionSource();
        var pending = new Entry
        {
            History = existing?.History,
            IssuedAt = existing?.IssuedAt ?? DateTime.MinValue,
            InFlight = completion.Task
        };
        cache[key] = pending;
        try
        {
            var dto = await load(productId, warehouseId, date.Date);
            if (dto is not null && cache.TryGetValue(key, out var current) && current.InFlight == completion.Task)
                cache[key] = new Entry { History = dto, IssuedAt = DateTime.UtcNow };
            return dto is not null;
        }
        catch
        {
            // ناموفق بودن پیش‌نمایش نباید فروش را ببندد؛ فرم همان بهای میانگین کالا را با
            // برچسب «تخمینی» نشان می‌دهد. شکست هم کش می‌شود تا در هر رندر دوباره پرسیده نشود.
            if (cache.TryGetValue(key, out var current) && current.InFlight == completion.Task)
                cache[key] = new Entry { History = current.History, IssuedAt = DateTime.UtcNow };
            return pending.History is not null;
        }
        finally
        {
            completion.SetResult();
        }
    }

    /// <summary>
    /// یک سطر فروش در حال نوشتن در فرم: شناسهٔ موقت یکتا، کالا و مقدار.
    /// کالا لازم است چون بازپخش برای هر کالا جداست و سطرِ کالای دیگر نباید در لایه‌های این
    /// کالا مصرف شود.
    /// </summary>
    public readonly record struct UnsavedLine(int LineId, int ProductId, decimal Quantity);

    /// <summary>
    /// بهای واحد یک سطر فرم. خروجی null یعنی تاریخچه در دسترس نیست (یا مقدار صفر است) و فرم
    /// باید بهای میانگین کالا را با برچسب «تخمینی» نشان دهد.
    /// </summary>
    /// <param name="lineId">شناسهٔ موقت یکتای سطر در فرم.</param>
    /// <param name="quantity">مقدار همین سطر.</param>
    /// <param name="otherUnsavedRows">سطرهای ذخیره‌نشدهٔ دیگرِ همین کالا که در فاکتور جلوتر مصرف می‌شوند.</param>
    public SaleCostEstimate? Estimate(int productId, int warehouseId, DateTime date, int lineId,
        decimal quantity, IEnumerable<UnsavedLine>? otherUnsavedRows = null)
    {
        if (quantity <= 0) return null;
        var dto = HistoryOf(productId, warehouseId, date);
        if (dto is null) return null;

        // همهٔ سطرهای همین کالا در یک بازپخش محاسبه می‌شوند: ستون سود هر سطر LineProfit را
        // جدا صدا می‌زند و بدون این کش، هر سطر یک بازپخش کامل می‌ساخت (فاکتورهای بلند).
        var rows = (otherUnsavedRows ?? Enumerable.Empty<UnsavedLine>())
            .Where(x => x.LineId != lineId && x.ProductId == productId && x.Quantity > 0)
            .Append(new UnsavedLine(lineId, productId, quantity))
            .GroupBy(x => x.LineId)
            .Select(g => g.Last())
            // شناسهٔ موقت سطرهای فرم نزولی است (هر سطر تازه یک عدد کمتر می‌گیرد)، پس ترتیب
            // نزولی همان ترتیب ساخت سطرهاست — همان ترتیبی که سرور با شناسهٔ سطر رعایت می‌کند.
            // سطر جاری هم در همین ترتیب می‌نشیند، نه به‌انتهای صف؛ وگرنه سطرهای میانی جابه‌جا می‌شوند.
            .OrderByDescending(x => x.LineId)
            .Take(MaxUnsavedMoves + 1)
            .ToList();
        var signature = string.Join('|', rows.Select(x => $"{x.LineId}:{x.Quantity}"));
        var key = (productId, warehouseId, date.Date, signature);
        if (!batches.TryGetValue(key, out var batch))
        {
            var moves = new List<SaleCostMove>(dto.Moves.Count + rows.Count);
            moves.AddRange(dto.Moves.Select(m => m.ToMove()));
            foreach (var row in rows)
                moves.Add(new SaleCostMove(row.LineId, TransactionType.Sale, row.Quantity, 0m));
            batch = SaleCostLayers.Compute(moves, rows.Select(r => r.LineId).ToList(), dto.Method, dto.DefaultCost);
            if (batches.Count > 32) batches.Clear(); // حافظهٔ محدود در حین تایپ مقدارها
            batches[key] = batch;
        }
        return batch.TryGetValue(lineId, out var estimate) ? estimate : null;
    }
}
