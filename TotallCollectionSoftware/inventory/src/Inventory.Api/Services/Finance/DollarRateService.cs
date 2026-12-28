using System.Globalization;
using System.Text.Json;
using Inventory.Api.Data;
using Inventory.Shared.Dtos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Inventory.Api.Services.Finance;

/// <summary>
/// نرخ دلار: دریافت از API، ثبت دستی، تاریخچه و تنظیمات.
/// <para>
/// قاعدهٔ اولویت: «آخرین رکورد ثبت‌شده» نرخ جاری است. نرخ دستیِ مدیر تا وقتی رکورد
/// تازه‌تری ثبت نشود معتبر می‌ماند؛ بنابراین به‌روزرسانی خودکار هرگز نرخ دستی را
/// بی‌خبر عوض نمی‌کند (فقط با دکمهٔ «به‌روزرسانی» یا ثبت دستی تازه).
/// </para>
/// </summary>
public interface IDollarRateService
{
    Task<DollarRateDto?> GetCurrentAsync(CancellationToken ct = default);
    Task<List<DollarRateDto>> GetHistoryAsync(int take, CancellationToken ct = default);
    Task<DollarRateDto> SetManualAsync(SetDollarRateDto dto, int? userId, string? userName, CancellationToken ct = default);
    Task<DollarRateDto> RefreshFromApiAsync(int? userId, string? userName, CancellationToken ct = default);
    /// <summary>نرخ لحظه‌ای از API بیرونی (برای فرم فاکتور) — با کش کوتاه و مهلت کوتاه.</summary>
    Task<DollarRateDto> GetLiveAsync(bool storeIfStale = true, CancellationToken ct = default);
    /// <summary>نوسان نرخ دلار در بازهٔ [from..to] همراه با نقاط نمودار.</summary>
    Task<DollarRangeDto> GetRangeAsync(DateTime from, DateTime to, CancellationToken ct = default);
    /// <summary>نرخ مؤثر در یک تاریخ (برای فاکتور با تاریخ سند).</summary>
    Task<DollarRateAtDateDto> GetRateAtAsync(DateTime date, CancellationToken ct = default);
    Task<DollarSettingsDto> GetSettingsAsync(CancellationToken ct = default);
    Task<DollarSettingsDto> SaveSettingsAsync(DollarSettingsDto dto, CancellationToken ct = default);
}

public class DollarRateService : IDollarRateService
{
    /// <summary>
    /// آدرس پیش‌فرض: نقطهٔ دادهٔ خودِ tgju.org که همان جدول‌های سایت را تغذیه می‌کند
    /// (بدون کلید، نرخ <b>بازار آزاد</b> به ریال، به‌روزرسانی در حد ثانیه).
    /// tgju API رسمی/مستند ندارد؛ این همان endpointی است که خودِ سایت استفاده می‌کند و
    /// ممکن است بدون اطلاع تغییر کند — برای همین آدرس در تنظیمات قابل تغییر است و
    /// هاست آینه (call1 → call) به‌صورت خودکار امتحان می‌شود.
    /// جایگزین بین‌المللی (نرخ رسمی): https://open.er-api.com/v6/latest/USD
    /// </summary>
    public const string DefaultApiUrl = "https://call1.tgju.org/ajax.json";

    // بازهٔ پذیرش نرخ — جلوی ثبت اشتباهی (مثلاً تومان به‌جای ریال یا یک عدد بی‌معنا) را می‌گیرد.
    private const decimal MinSane = 1_000m;
    private const decimal MaxSane = 100_000_000m;

    private readonly AppDbContext _db;
    private readonly IHttpClientFactory _http;
    private readonly ILogger<DollarRateService> _logger;

    public DollarRateService(AppDbContext db, IHttpClientFactory http, ILogger<DollarRateService> logger)
    {
        _db = db;
        _http = http;
        _logger = logger;
    }

    /// <summary>
    /// حد پایین تاریخ معتبر برای رکورد نرخ. رکوردهایی که <c>CreatedAt</c> آن‌ها پیش‌فرض
    /// (0001-01-01) مانده باشد، تاریخ شمسی‌شان منفی («-0621/10/11») می‌شود و نمودار و
    /// بازهٔ نوسان را خراب می‌کنند؛ بنابراین از همهٔ محاسبه‌ها حذف می‌شوند.
    /// </summary>
    private static readonly DateTime SaneFrom = new(2000, 1, 1);

    private static bool IsSaneRow(DateTime at) => at > SaneFrom;

    private static DollarRateDto Map(DollarRate r) => new()
    {
        Id = r.Id,
        Rate = r.Rate,
        Source = r.Source,
        SourceDetail = r.SourceDetail,
        CreatedAt = r.CreatedAt,
        CreatedByName = r.CreatedByName
    };

    public async Task<DollarRateDto?> GetCurrentAsync(CancellationToken ct = default)
    {
        var row = await _db.DollarRates.AsNoTracking()
            .Where(r => r.CreatedAt > SaneFrom)
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)
            .FirstOrDefaultAsync(ct);
        return row == null ? null : Map(row);
    }

    /// <summary>
    /// نرخ مؤثر در تاریخ سند: آخرین رکوردی که <c>CreatedAt</c> آن پیش از پایان آن روز است.
    /// اگر تاریخ سند قدیمی‌تر از اولین نرخ ثبت‌شده باشد، قدیمی‌ترین نرخ برگردانده می‌شود و
    /// <c>OlderThanFirstRecord = true</c> می‌شود تا نوار نرخ فاکتور خالی نماند.
    /// </summary>
    public async Task<DollarRateAtDateDto> GetRateAtAsync(DateTime date, CancellationToken ct = default)
    {
        var end = date.Date.AddDays(1);
        var row = await _db.DollarRates.AsNoTracking()
            .Where(r => r.CreatedAt < end && r.CreatedAt > SaneFrom)
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)
            .FirstOrDefaultAsync(ct);

        var older = false;
        if (row == null)
        {
            row = await _db.DollarRates.AsNoTracking()
                .Where(r => r.CreatedAt > SaneFrom)
                .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id)
                .FirstOrDefaultAsync(ct);
            older = row != null;
        }

        return new DollarRateAtDateDto
        {
            Rate = row?.Rate,
            EffectiveAt = row?.CreatedAt,
            OlderThanFirstRecord = older,
            Source = row?.Source
        };
    }

    /// <summary>
    /// نوسان نرخ دلار بین دو تاریخ (مثلاً ورود کالا → تاریخ فاکتور).
    /// نرخ ابتدا/انتهای بازه از «آخرین رکورد پیش از آن تاریخ» گرفته می‌شود تا اگر در آن
    /// روز نرخی ثبت نشده باشد، بازه بی‌نرخ نماند. نقاط نمودار حداکثر ۴۰۰ مورد نمونه‌برداری می‌شوند.
    /// </summary>
    public async Task<DollarRangeDto> GetRangeAsync(DateTime from, DateTime to, CancellationToken ct = default)
    {
        var start = from.Date;
        var end = to.Date;
        if (end < start) (start, end) = (end, start);

        var rows = await _db.DollarRates.AsNoTracking()
            .Where(r => r.CreatedAt < end.AddDays(1) && r.CreatedAt > SaneFrom)
            .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id)
            .Select(r => new { r.Id, r.Rate, r.CreatedAt })
            .ToListAsync(ct);
        rows = rows.Where(r => IsSaneRow(r.CreatedAt) && r.Rate > 0).ToList();

        var fromRow = rows.LastOrDefault(r => r.CreatedAt.Date <= start) ?? rows.FirstOrDefault();
        var toRow = rows.LastOrDefault(r => r.CreatedAt.Date <= end) ?? rows.LastOrDefault();

        // نقاط نمودار: یک نقطه برای هر روز از «تاریخ مبنا» تا «تاریخ فاکتور»، تا محور
        // تاریخ واقعاً کل بازه را نشان دهد. نرخ هر روز = آخرین نرخ ثبت‌شدهٔ همان روز؛
        // روزهای بدون نرخ null می‌مانند و در نمودار شکاف می‌سازند.
        var byDay = new Dictionary<DateTime, decimal>();
        foreach (var g in rows.GroupBy(r => r.CreatedAt.Date))
            byDay[g.Key] = g.OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).Last().Rate;

        var totalDays = (end - start).Days;
        var stepDays = totalDays > 400 ? 7 : 1;   // بازهٔ خیلی بلند: نمونه‌برداری هفتگی
        var points = new List<DollarRangePointDto>();
        void AddPoint(DateTime day)
        {
            decimal? rate = byDay.TryGetValue(day, out var rt) ? rt : null;
            if (rate is null && stepDays > 1)
            {
                var weekEnd = day.AddDays(6);
                var hit = byDay.Where(kv => kv.Key >= day && kv.Key <= weekEnd)
                               .OrderBy(kv => kv.Key).LastOrDefault();
                if (hit.Key != default) rate = hit.Value;
            }
            points.Add(new DollarRangePointDto { At = day, Rate = rate });
        }
        for (var d = start; d <= end; d = d.AddDays(stepDays)) AddPoint(d);
        if (points.Count == 0 || points[^1].At.Date != end) AddPoint(end);
        if (points.Count > 400)
        {
            var step = (int)Math.Ceiling(points.Count / 400.0);
            points = points.Where((_, i) => i % step == 0 || i == points.Count - 1).ToList();
        }

        var hasBoth = fromRow is { Rate: > 0 } && toRow is { Rate: > 0 };
        var delta = hasBoth ? (toRow!.Rate / fromRow!.Rate - 1m) * 100m : 0m;

        return new DollarRangeDto
        {
            From = start,
            To = end,
            RateFrom = fromRow?.Rate,
            AtFrom = fromRow?.CreatedAt,
            RateTo = toRow?.Rate,
            AtTo = toRow?.CreatedAt,
            DeltaPercent = decimal.Round(delta, 2),
            HasBothRates = hasBoth,
            FromBeforeFirstRecord = rows.Count > 0 && !rows.Any(r => r.CreatedAt.Date <= start),
            Points = points
        };
    }

    public async Task<List<DollarRateDto>> GetHistoryAsync(int take, CancellationToken ct = default)
    {
        take = take <= 0 ? 30 : Math.Min(take, 200);
        var rows = await _db.DollarRates.AsNoTracking()
            .Where(r => r.CreatedAt > SaneFrom)
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)
            .Take(take)
            .ToListAsync(ct);
        return rows.Select(Map).ToList();
    }

    public async Task<DollarRateDto> SetManualAsync(SetDollarRateDto dto, int? userId, string? userName, CancellationToken ct = default)
    {
        var rate = dto.Rate;
        if (rate < MinSane || rate > MaxSane)
            throw new Exception($"نرخ دلار باید بین {MinSane:#,0} و {MaxSane:#,0} ریال باشد. عدد وارد‌شده: {rate:#,0}");

        var row = new DollarRate
        {
            Rate = decimal.Round(rate, 4),
            Source = "manual",
            SourceDetail = string.IsNullOrWhiteSpace(dto.Note) ? "ثبت دستی" : dto.Note!.Trim(),
            CreatedAt = DateTime.Now,
            CreatedByUserId = userId,
            CreatedByName = userName
        };
        _db.DollarRates.Add(row);
        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("نرخ دلار به‌صورت دستی ثبت شد: {Rate} ریال — کاربر {User}", row.Rate, userName ?? userId?.ToString() ?? "—");
        return Map(row);
    }

    // کش خیلی کوتاه نرخ لحظه‌ای: چند فاکتور پشت‌سرهم نباید هر بار به اینترنت بزند.
    private static readonly object LiveLock = new();
    private static (decimal Rate, DateTime At)? liveCache;
    private static readonly TimeSpan LiveCacheFor = TimeSpan.FromSeconds(60);

    /// <summary>
    /// نرخ «همین لحظه» از API بیرونی. اگر کمتر از یک دقیقه پیش گرفته شده باشد همان مقدار
    /// برگردانده می‌شود (بدون درخواست تازه) و مهلت کل درخواست ۸ ثانیه است تا باز شدن فرم
    /// فاکتور هرگز پشت اینترنت گیر نکند.
    /// </summary>
    public async Task<DollarRateDto> GetLiveAsync(bool storeIfStale = true, CancellationToken ct = default)
    {
        lock (LiveLock)
        {
            if (liveCache is { } cached && DateTime.Now - cached.At < LiveCacheFor)
                return new DollarRateDto { Rate = cached.Rate, Source = "auto", SourceDetail = "cache", CreatedAt = cached.At };
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(8));
        var (rate, url) = await FetchFromApiAsync(cts.Token);
        lock (LiveLock) liveCache = (rate, DateTime.Now);

        // ثبت در تاریخچه فقط اگر نرخ تازه‌ای برای امروز لازم باشد (حداکثر هر ۳۰ دقیقه).
        if (storeIfStale)
        {
            try
            {
                var last = await _db.DollarRates.AsNoTracking()
                    .Where(r => r.CreatedAt > SaneFrom)
                    .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)
                    .Select(r => (DateTime?)r.CreatedAt)
                    .FirstOrDefaultAsync(ct);
                if (last is null || DateTime.Now - last.Value >= TimeSpan.FromMinutes(30))
                {
                    var row = new DollarRate
                    {
                        Rate = decimal.Round(rate, 4),
                        Source = "auto",
                        SourceDetail = url,
                        CreatedAt = DateTime.Now,
                        CreatedByName = "نرخ لحظه‌ای فاکتور"
                    };
                    _db.DollarRates.Add(row);
                    await _db.SaveChangesAsync(ct);
                    return Map(row);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "ثبت نرخ لحظه‌ای دلار در تاریخچه انجام نشد.");
            }
        }

        return new DollarRateDto { Rate = rate, Source = "auto", SourceDetail = url, CreatedAt = DateTime.Now };
    }

    /// <summary>درخواست نرخ از API بیرونی (با هاست آینه) و اعتبارسنجی بازهٔ منطقی.</summary>
    private async Task<(decimal Rate, string Url)> FetchFromApiAsync(CancellationToken ct)
    {
        var settings = await GetSettingsAsync(ct);
        var url = string.IsNullOrWhiteSpace(settings.ApiUrl) ? DefaultApiUrl : settings.ApiUrl!.Trim();

        // tgju دو هاست آینه دارد؛ اگر یکی جواب نداد دیگری امتحان می‌شود.
        var candidates = new List<string> { url };
        if (url.Contains("tgju.org", StringComparison.OrdinalIgnoreCase))
        {
            if (url.Contains("//call1.", StringComparison.OrdinalIgnoreCase))
                candidates.Add(url.Replace("//call1.", "//call.", StringComparison.OrdinalIgnoreCase));
            else if (url.Contains("//call.", StringComparison.OrdinalIgnoreCase))
                candidates.Add(url.Replace("//call.", "//call1.", StringComparison.OrdinalIgnoreCase));
        }

        string json = "";
        string? usedUrl = null;
        string? fetchError = null;
        foreach (var candidate in candidates)
        {
            try
            {
                var client = _http.CreateClient("dollar");
                using var resp = await client.GetAsync(candidate, ct);
                if (!resp.IsSuccessStatusCode)
                {
                    fetchError = $"پاسخ {(int)resp.StatusCode}";
                    continue;
                }
                json = await resp.Content.ReadAsStringAsync(ct);
                usedUrl = candidate;
                fetchError = null;
                break;
            }
            catch (OperationCanceledException)
            {
                throw new Exception("دریافت نرخ دلار زمان‌بر شد و لغو شد. اتصال اینترنت سرور را بررسی کنید یا نرخ را دستی ثبت کنید.");
            }
            catch (HttpRequestException ex)
            {
                fetchError = ex.Message;
            }
        }

        if (usedUrl == null)
            throw new Exception($"دریافت نرخ دلار از API ناموفق بود: {fetchError ?? "بدون پاسخ"} — آدرس: {url} — اگر سرور به اینترنت دسترسی ندارد، نرخ را دستی ثبت کنید.");

        var parsed = ExtractRate(json);
        if (parsed is not decimal rate || rate < MinSane || rate > MaxSane)
            throw new Exception($"نرخ IRR در پاسخ API پیدا نشد یا غیرمنطقی بود (مقدار: {parsed?.ToString() ?? "—"}). آدرس API را در تنظیمات بررسی کنید (کلید مورد انتظار: IRR).");

        return (rate, usedUrl);
    }

    public async Task<DollarRateDto> RefreshFromApiAsync(int? userId, string? userName, CancellationToken ct = default)
    {
        var (rate, usedUrl) = await FetchFromApiAsync(ct);
        var row = new DollarRate
        {
            Rate = decimal.Round(rate, 4),
            Source = "auto",
            SourceDetail = usedUrl,
            CreatedAt = DateTime.Now,
            CreatedByUserId = userId,
            CreatedByName = userName
        };
        _db.DollarRates.Add(row);
        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("نرخ دلار از API دریافت شد: {Rate} ریال — {Url}", row.Rate, usedUrl);
        return Map(row);
    }

    public async Task<DollarSettingsDto> GetSettingsAsync(CancellationToken ct = default)
    {
        var st = await _db.AppSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        var hasAuto = await _db.DollarRates.AsNoTracking().AnyAsync(r => r.Source == "auto", ct);
        return new DollarSettingsDto
        {
            ApiUrl = string.IsNullOrWhiteSpace(st?.DollarApiUrl) ? DefaultApiUrl : st!.DollarApiUrl,
            AutoRefreshHours = st?.DollarAutoRefreshHours ?? 12,
            LastFetchOk = hasAuto
        };
    }

    public async Task<DollarSettingsDto> SaveSettingsAsync(DollarSettingsDto dto, CancellationToken ct = default)
    {
        var st = await _db.AppSettings.FirstOrDefaultAsync(ct);
        if (st == null) { st = new AppSetting(); _db.AppSettings.Add(st); }

        st.DollarApiUrl = string.IsNullOrWhiteSpace(dto.ApiUrl) ? null : dto.ApiUrl!.Trim();
        st.DollarAutoRefreshHours = Math.Clamp(dto.AutoRefreshHours, 0, 720);
        await _db.SaveChangesAsync(ct);
        return await GetSettingsAsync(ct);
    }

    // ==================== استخراج نرخ از JSON ====================

    /// <summary>
    /// نرخ IRR را از ساختارهای رایج APIها می‌خواند:
    /// <c>rates.IRR</c> (open.er-api.com) · <c>conversion_rates.IRR</c> (exchangerate-api) ·
    /// <c>data.rates.IRR</c> · <c>data.IRR</c> · <c>rate</c> · <c>IRR</c>
    /// </summary>
    internal static decimal? ExtractRate(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var paths = new[]
            {
                // tgju.org — نقطهٔ دادهٔ خود سایت: {"current":{"price_dollar_rl":{"p":"2,862,000",...}}}
                new[] { "current", "price_dollar_rl", "p" },
                new[] { "current", "price_dollar_rl" },
                new[] { "price_dollar_rl", "p" },
                new[] { "rates", "IRR" },
                new[] { "conversion_rates", "IRR" },
                new[] { "data", "rates", "IRR" },
                new[] { "data", "IRR" },
                new[] { "rate" },
                new[] { "IRR" }
            };
            foreach (var path in paths)
                if (TryReadPath(root, path, out var value))
                    return value;
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryReadPath(JsonElement element, string[] path, out decimal value)
    {
        value = 0m;
        var current = element;
        foreach (var key in path)
        {
            if (current.ValueKind != JsonValueKind.Object) return false;
            if (!current.TryGetProperty(key, out var next)) return false;
            current = next;
        }

        if (current.ValueKind == JsonValueKind.Number) { value = current.GetDecimal(); return true; }
        if (current.ValueKind == JsonValueKind.String && TryParseLoose(current.GetString(), out var parsed))
        {
            value = parsed;
            return true;
        }
        return false;
    }

    /// <summary>
    /// خواندن عدد از رشتهٔ «۲٬۸۶۲٬۰۰۰» یا «2,862,000» — tgju قیمت را با جداکنندهٔ هزارگان
    /// و رقم فارسی برمی‌گرداند، پس Parse ساده شکست می‌خورد.
    /// </summary>
    private static bool TryParseLoose(string? text, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var sb = new System.Text.StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch >= '۰' && ch <= '۹') sb.Append((char)('0' + (ch - '۰')));
            else if (ch >= '٠' && ch <= '٩') sb.Append((char)('0' + (ch - '٠')));
            else if (char.IsDigit(ch) || ch == '.') sb.Append(ch);
            else if (ch == '٫') sb.Append('.');
        }
        return decimal.TryParse(sb.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out value);
    }
}
