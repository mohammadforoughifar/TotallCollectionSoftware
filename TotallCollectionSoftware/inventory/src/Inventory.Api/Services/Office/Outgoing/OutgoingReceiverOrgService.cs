using Inventory.Api.Data;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services.Office.Outgoing;

/// <summary>فهرست شخصی «سازمان‌های مقصد» در فرم نامه صادره — هر کاربر فقط فهرست خودش را می‌بیند و تغییر می‌دهد.</summary>
public interface IOutgoingReceiverOrgService
{
    Task<List<OutgoingReceiverOrgDto>> GetMineAsync(int userId, Paging.Request? pagination = null);

    /// <summary>افزودن به فهرست کاربر؛ اگر همین سازمان از قبل باشد همان ردیف برگردانده می‌شود.</summary>
    Task<OutgoingReceiverOrgDto> AddAsync(string title, int userId);

    Task DeleteAsync(int id, int userId);
}

public class OutgoingReceiverOrgService : IOutgoingReceiverOrgService
{
    private const int MaxTitle = 250;
    private readonly AppDbContext _db;

    public OutgoingReceiverOrgService(AppDbContext db) => _db = db;

    public Task<List<OutgoingReceiverOrgDto>> GetMineAsync(int userId, Paging.Request? pagination = null) =>
        Mine(userId)
            .OrderBy(o => o.Title).ThenBy(o => o.Id)
            .Select(o => new OutgoingReceiverOrgDto { Id = o.Id, Title = o.Title })
            .ToPageListAsync(pagination);

    public async Task<OutgoingReceiverOrgDto> AddAsync(string title, int userId)
    {
        title = string.Join(' ', (title ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var key = Fa.SearchKey(title);
        if (key.Length == 0) throw new Exception("نام سازمان مقصد را وارد کنید.");
        if (title.Length > MaxTitle) throw new Exception("نام سازمان مقصد حداکثر ۲۵۰ کاراکتر است.");

        // تفاوت‌هایی مثل «ك» و «ک»، «تأمین» و «تامین» یا فاصله و نیم‌فاصله، سازمان تکراری نمی‌سازد
        var existing = (await GetMineAsync(userId)).FirstOrDefault(o => Fa.SearchKey(o.Title) == key);
        if (existing is not null) return existing;

        var row = new OutgoingReceiverOrg { UserId = userId, Title = title };
        _db.OutgoingReceiverOrgs.Add(row);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // همین نام هم‌زمان (مثلاً از تب دیگر) ثبت شده و ایندکس یکتا جلوی ردیف دوم را گرفته است
            _db.Entry(row).State = EntityState.Detached;
            row = await Mine(userId).FirstOrDefaultAsync(o => o.Title == title);
            if (row is null) throw;
        }
        return new OutgoingReceiverOrgDto { Id = row.Id, Title = row.Title };
    }

    public async Task DeleteAsync(int id, int userId)
    {
        var row = await _db.OutgoingReceiverOrgs.FirstOrDefaultAsync(o => o.Id == id && o.UserId == userId)
            ?? throw new Exception("این سازمان در فهرست شما پیدا نشد.");
        _db.OutgoingReceiverOrgs.Remove(row);
        await _db.SaveChangesAsync();
    }

    private IQueryable<OutgoingReceiverOrg> Mine(int userId) =>
        _db.OutgoingReceiverOrgs.AsNoTracking().Where(o => o.UserId == userId);
}
