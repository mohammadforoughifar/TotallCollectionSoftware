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
    Task<DollarSettingsDto> GetSettingsAsync(CancellationToken ct = default);
    Task<DollarSettingsDto> SaveSettingsAsync(DollarSettingsDto dto, CancellationToken ct = default);
}

public class DollarRateService : IDollarRateService
{
    /// <summary>آدرس پیش‌فرض: نرخ بین‌المللی بدون کلید. برای بازار آزاد، آدرس/کلید را در تنظیمات عوض کنید.</summary>
    public const string DefaultApiUrl = "https://open.er-api.com/v6/latest/USD";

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
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)
            .FirstOrDefaultAsync(ct);
        return row == null ? null : Map(row);
    }

    public async Task<List<DollarRateDto>> GetHistoryAsync(int take, CancellationToken ct = default)
    {
        take = take <= 0 ? 30 : Math.Min(take, 200);
        var rows = await _db.DollarRates.AsNoTracking()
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

    public async Task<DollarRateDto> RefreshFromApiAsync(int? userId, string? userName, CancellationToken ct = default)
    {
        var settings = await GetSettingsAsync(ct);
        var url = string.IsNullOrWhiteSpace(settings.ApiUrl) ? DefaultApiUrl : settings.ApiUrl!.Trim();

        string json = "";
        string? fetchError = null;
        try
        {
            var client = _http.CreateClient("dollar");
            using var resp = await client.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode)
                fetchError = $"سرویس نرخ ارز پاسخ {(int)resp.StatusCode} داد.";
            else
                json = await resp.Content.ReadAsStringAsync(ct);
        }
        catch (OperationCanceledException)
        {
            throw new Exception("دریافت نرخ دلار زمان‌بر شد و لغو شد. اتصال اینترنت سرور را بررسی کنید یا نرخ را دستی ثبت کنید.");
        }
        catch (HttpRequestException ex)
        {
            fetchError = ex.Message;
        }

        if (fetchError != null)
            throw new Exception($"دریافت نرخ دلار از API ناموفق بود: {fetchError} — آدرس: {url} — اگر سرور به اینترنت دسترسی ندارد، نرخ را دستی ثبت کنید.");

        var parsed = ExtractRate(json);
        if (parsed is not decimal rate || rate < MinSane || rate > MaxSane)
            throw new Exception($"نرخ IRR در پاسخ API پیدا نشد یا غیرمنطقی بود (مقدار: {parsed?.ToString() ?? "—"}). آدرس API را در تنظیمات بررسی کنید (کلید مورد انتظار: IRR).");

        var row = new DollarRate
        {
            Rate = decimal.Round(rate, 4),
            Source = "auto",
            SourceDetail = url,
            CreatedAt = DateTime.Now,
            CreatedByUserId = userId,
            CreatedByName = userName
        };
        _db.DollarRates.Add(row);
        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("نرخ دلار از API دریافت شد: {Rate} ریال — {Url}", row.Rate, url);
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
        if (current.ValueKind == JsonValueKind.String &&
            decimal.TryParse(current.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed))
        {
            value = parsed;
            return true;
        }
        return false;
    }
}
