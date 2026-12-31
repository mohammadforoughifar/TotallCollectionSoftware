using System.Collections;
using System.Reflection;
using Inventory.Api.Data;
using Microsoft.EntityFrameworkCore;
using TaxCollectData.Library.Business;

namespace Inventory.Api.Services.Moadian;

/// <summary>
/// هم‌گام‌سازی «اطلاعات پایهٔ کالا/خدمت و واحد سنجش» از سامانهٔ مؤدیان (سرویس <c>GET_SERVICE_STUFF_LIST</c>).
/// <para>
/// چرا بازتاب (Reflection)؟ امضای دقیق این متد در نسخه‌های SDK یکسان نیست؛ بنابراین متد با نام
/// پیدا و صدا زده می‌شود تا پروژه هرگز به‌خاطر تغییر نسخهٔ بسته کامپایل نشود. اگر SDK
/// این متد را نداشته باشد یا پاسخ ندهد، پیام فارسی برمی‌گردد و اطلاعات فعلی دست‌نخورده می‌ماند.
/// </para>
/// </summary>
public static class MoadianShopStuffSync
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public sealed class SyncResult
    {
        public int GoodsAdded { get; set; }
        public int GoodsUpdated { get; set; }
        public int UnitsAdded { get; set; }
        public bool Success { get; set; }
        public string Message { get; set; } = "";
    }

    public static async Task<SyncResult> SyncAsync(AppDbContext db, int cpInfoId, int pages = 3, int size = 100)
    {
        var result = new SyncResult();
        if (!await Gate.WaitAsync(TimeSpan.FromSeconds(5)))
        {
            result.Message = "هم‌گام‌سازی دیگری در جریان است؛ چند لحظه بعد دوباره تلاش کنید.";
            return result;
        }

        try
        {
            var api = TaxApiService.Instance.TaxApis;
            var method = api.GetType().GetMethods()
                .FirstOrDefault(m => m.Name == "GetServiceStuffList" && m.GetParameters().Length == 1);
            if (method is null)
            {
                result.Message = "نسخهٔ فعلی کتابخانهٔ مؤدیان، سرویس «فهرست کالا/خدمت» را ارائه نمی‌کند؛ از ورود اکسل یا ثبت دستی استفاده کنید.";
                return result;
            }

            var requestType = method.GetParameters()[0].ParameterType;
            var goods = await db.GoodsOrServices.Where(g => !g.IsDelete && g.CpInfo == cpInfoId).ToListAsync();
            var units = await db.UnitOfMeasurements.Where(u => !u.IsDelete && u.CpInfo == cpInfoId).ToListAsync();
            var goodsByIrc = goods.Where(g => !string.IsNullOrWhiteSpace(g.UniqueIdentifier))
                .GroupBy(g => g.UniqueIdentifier!.Trim()).ToDictionary(g => g.Key, g => g.First());
            var unitsByCode = units.Where(u => !string.IsNullOrWhiteSpace(u.Code))
                .GroupBy(u => u.Code!.Trim()).ToDictionary(u => u.Key, u => u.First());

            var received = 0;
            for (var page = 1; page <= Math.Clamp(pages, 1, 20); page++)
            {
                object? request;
                try
                {
                    request = Activator.CreateInstance(requestType);
                    requestType.GetProperty("Page")?.SetValue(request, page);
                    requestType.GetProperty("Size")?.SetValue(request, Math.Clamp(size, 1, 500));
                }
                catch
                {
                    result.Message = "ساخت درخواست فهرست کالا/خدمت ممکن نشد (نسخهٔ SDK ناسازگار است).";
                    return result;
                }

                var items = TryFetch(method, api, request);
                if (items.Count == 0) break;
                received += items.Count;

                foreach (var item in items)
                {
                    var code = Text(item, "StuffId", "Id", "Irc", "IrcId", "Code", "StuffCode");
                    if (string.IsNullOrWhiteSpace(code)) continue;
                    code = code.Trim();
                    var name = Text(item, "Name", "StuffName", "Title", "Description") ?? code;
                    var unitName = Text(item, "UnitName", "Unit", "MeasureUnit", "MuName");
                    var unitCode = Text(item, "UnitId", "Mu", "UnitCode");

                    if (goodsByIrc.TryGetValue(code, out var existing))
                    {
                        var changed = false;
                        if (!string.IsNullOrWhiteSpace(name) && existing.Name != name) { existing.Name = name; changed = true; }
                        if (!string.IsNullOrWhiteSpace(unitName) && string.IsNullOrWhiteSpace(existing.UnitOfMeasurement))
                        { existing.UnitOfMeasurement = unitName; changed = true; }
                        if (changed) result.GoodsUpdated++;
                    }
                    else
                    {
                        var row = new GoodsOrService
                        {
                            CpInfo = cpInfoId,
                            Name = name,
                            UniqueIdentifier = code,
                            UnitOfMeasurement = unitName,
                            ValueAddedPercentage = 0,
                            Price = 0
                        };
                        db.GoodsOrServices.Add(row);
                        goodsByIrc[code] = row;
                        result.GoodsAdded++;
                    }

                    if (!string.IsNullOrWhiteSpace(unitCode) && !string.IsNullOrWhiteSpace(unitName)
                        && !unitsByCode.ContainsKey(unitCode.Trim()))
                    {
                        var unit = new UnitOfMeasurement { CpInfo = cpInfoId, Name = unitName, Code = unitCode.Trim() };
                        db.UnitOfMeasurements.Add(unit);
                        unitsByCode[unit.Code!] = unit;
                        result.UnitsAdded++;
                    }
                }
            }

            await db.SaveChangesAsync();
            result.Success = true;
            result.Message = received == 0
                ? "سامانه پاسخی نداد (یا فهرست خالی بود). اطلاعات فعلی تغییر نکرد."
                : $"هم‌گام‌سازی انجام شد: {result.GoodsAdded} قلم کالا/خدمت جدید، {result.GoodsUpdated} به‌روزرسانی، {result.UnitsAdded} واحد سنجش جدید.";
            return result;
        }
        catch (Exception ex)
        {
            result.Message = $"هم‌گام‌سازی ناموفق بود: {ex.GetBaseException().Message}";
            return result;
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>صدا زدن متد SDK و استخراج فهرست آیتم‌ها از پاسخ (Task یا پاسخ همگام).</summary>
    private static List<object> TryFetch(MethodInfo method, object api, object? request)
    {
        var raw = method.Invoke(api, new[] { request });
        if (raw is Task task)
        {
            if (!task.Wait(TimeSpan.FromSeconds(45))) return new List<object>();
            raw = task.GetType().GetProperty("Result")?.GetValue(task);
        }
        return ExtractItems(raw, 0);
    }

    private static List<object> ExtractItems(object? node, int depth)
    {
        if (node is null || depth > 3) return new List<object>();
        if (node is string) return new List<object>();
        if (node is IEnumerable enumerable)
            return enumerable.Cast<object>().Where(x => x is not null).ToList();

        foreach (var name in new[] { "Result", "Results", "Data", "Items", "Content", "List" })
        {
            var value = node.GetType().GetProperty(name)?.GetValue(node);
            var items = ExtractItems(value, depth + 1);
            if (items.Count > 0) return items;
        }
        return new List<object>();
    }

    private static string? Text(object item, params string[] names)
    {
        var type = item.GetType();
        foreach (var name in names)
        {
            var value = type.GetProperty(name)?.GetValue(item)?.ToString();
            if (!string.IsNullOrWhiteSpace(value)) return value;
        }
        return null;
    }
}
