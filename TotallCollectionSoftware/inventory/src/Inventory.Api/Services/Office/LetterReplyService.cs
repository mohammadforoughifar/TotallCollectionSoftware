using Inventory.Api.Data;
using Inventory.Api.Hubs;
using Inventory.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services;

public sealed record LetterReplyAccess(bool CanView, bool IsParticipant);

/// <summary>
/// Letter authorization and per-message privacy are separate. A privileged letter
/// viewer is never automatically a private-message participant. All history writes
/// are inserts; a follow-up never changes an Erja workflow/signature state.
/// </summary>
public sealed class LetterReplyService(AppDbContext db, INotifyService notify)
{
    public static int SourceType(string kind) => kind switch { "inner" => 1, "outgoing" => 2, "incoming" => 3, _ => 0 };
    public static string? Module(string kind) => kind switch { "inner" => "InnerLetters", "outgoing" => "OutgoingLetters", "incoming" => "IncomingLetters", _ => null };
    private IQueryable<LetterReply> Replies => db.Set<LetterReply>();

    public async Task<LetterReplyAccess> GetAccessAsync(string kind, int sourceId, int userId, bool privilegedLetterRead = false, CancellationToken ct = default)
    {
        var type = SourceType(kind);
        if (type == 0 || sourceId <= 0 || userId <= 0) return new(false, false);
        // Scalar authorization only: no body, attachments, signature bytes, user join
        // or IgnoreQueryFilters. This matches the existing per-kind detail audience.
        var source = await db.LetterSources.AsNoTracking()
            .Where(s => s.Id == sourceId && s.SourceType == type && !s.IsDelete
                && (type == 1 ? s.InnerLetter != null && !s.InnerLetter.IsDelete
                    : type == 2 ? s.OutgoingLetter != null && !s.OutgoingLetter.IsDelete
                    : s.IncomingLetter != null && !s.IncomingLetter.IsDelete))
            .Select(s => new
            {
                Participant = (type == 1 ? s.InnerLetter!.CreatorUserId : type == 2 ? s.OutgoingLetter!.CreatorUserId : s.IncomingLetter!.CreateUserId) == userId
                    || s.Erjas.Any(e => !e.IsDelete && (e.ReciverUserId == userId || e.SenderUserId == userId))
                    || (type == 2 && s.OutgoingSigners.Any(x => !x.IsDelete && x.UserId == userId))
            }).FirstOrDefaultAsync(ct);
        return source is null ? new(false, false) : new(source.Participant || privilegedLetterRead, source.Participant);
    }

    private IQueryable<LetterReply> Visible(int sourceId, int userId) => Replies.AsNoTracking()
        .Where(r => r.SourceId == sourceId && (r.ShowForAll || r.AuthorUserId == userId || r.AddresseeUserId == userId));

    private IQueryable<LetterReplyDto> Project(IQueryable<LetterReply> query, int sourceId, int userId) =>
        from r in query
        join parent in Visible(sourceId, userId) on r.ParentReplyId equals (long?)parent.Id into parents
        from p in parents.DefaultIfEmpty()
        select new LetterReplyDto
        {
            Id = r.Id, ErjaId = r.ErjaId, AuthorUserId = r.AuthorUserId, AuthorName = r.AuthorName,
            AddresseeUserId = r.AddresseeUserId, AddresseeName = r.AddresseeName,
            Text = r.Text, CreatedAt = r.CreatedAt, ShowForAll = r.ShowForAll,
            TypeTaeed = r.TypeTaeed, IsLegacy = r.IsLegacy,
            ParentReplyId = p == null ? null : p.Id,
            ParentAuthorName = p == null ? null : p.AuthorName,
            ParentExcerpt = p == null ? null : (p.Text.Length > 180 ? p.Text.Substring(0, 180) + "…" : p.Text)
        };

    public async Task<LetterReplyPageDto> GetPageAsync(string kind, int sourceId, int userId,
        bool privilegedLetterRead = false, bool canWriteModule = false, long? beforeId = null, int pageSize = 30, CancellationToken ct = default)
    {
        var access = await GetAccessAsync(kind, sourceId, userId, privilegedLetterRead, ct);
        if (!access.CanView) throw new UnauthorizedAccessException("نامه پیدا نشد یا اجازهٔ مشاهدهٔ آن را ندارید.");
        var size = Math.Clamp(pageSize, 1, 50);
        var query = Visible(sourceId, userId);
        if (beforeId.HasValue)
        {
            // Cursor lookup is filtered too: a guessed private/foreign ID cannot
            // influence pagination. Nullable legacy dates sort before known dates.
            var anchor = await query.Where(r => r.Id == beforeId.Value)
                .Select(r => new { r.Id, r.CreatedAt }).SingleOrDefaultAsync(ct)
                ?? throw new UnauthorizedAccessException("موقعیت پاسخ‌ها معتبر نیست.");
            query = anchor.CreatedAt.HasValue
                ? query.Where(r => r.CreatedAt == null || r.CreatedAt < anchor.CreatedAt || (r.CreatedAt == anchor.CreatedAt && r.Id < anchor.Id))
                : query.Where(r => r.CreatedAt == null && r.Id < anchor.Id);
        }
        // Filter BEFORE page/sentinel/quote projection. Hidden rows never affect
        // HasOlder, cursor, counts or quoted author/text, even for an administrator.
        var rows = await Project(query.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).Take(size + 1), sourceId, userId)
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).ToListAsync(ct);
        var hasOlder = rows.Count > size;
        if (hasOlder) rows.RemoveAt(rows.Count - 1);
        rows.Reverse();
        var canReply = canWriteModule && access.IsParticipant;
        int? answerErjaId = canReply ? await db.Erjas.AsNoTracking()
            .Where(e => e.SourceId == sourceId && !e.IsDelete && e.ReciverUserId == userId)
            .OrderByDescending(e => e.Date).ThenByDescending(e => e.ErjaId)
            .Select(e => (int?)e.ErjaId).FirstOrDefaultAsync(ct) : null;
        return new() { Items = rows, HasOlder = hasOlder, BeforeId = rows.Count == 0 ? null : rows[0].Id,
            CanReply = canReply, AnswerErjaId = answerErjaId };
    }

    public async Task<LetterReplyDto> AddFollowUpAsync(string kind, int sourceId, AddLetterReplyDto dto, int userId, string userName)
    {
        var access = await GetAccessAsync(kind, sourceId, userId);
        if (!access.IsParticipant) throw new UnauthorizedAccessException("اجازهٔ ثبت پاسخ در این نامه را ندارید.");
        var text = ValidateText(dto.Text);
        if (dto.RequestId == Guid.Empty) throw new InvalidOperationException("شناسهٔ ثبت پاسخ معتبر نیست؛ فرم را دوباره باز کنید.");
        // Same error for hidden, nonexistent and cross-letter parents; never fetch
        // an unfiltered parent's text in order to validate a guessed ID.
        var parent = await Visible(sourceId, userId).SingleOrDefaultAsync(r => r.Id == dto.ParentReplyId)
            ?? throw new UnauthorizedAccessException("پاسخ موردنظر پیدا نشد یا اجازهٔ پاسخ‌دادن به آن را ندارید.");
        var targetId = parent.AuthorUserId == userId ? parent.AddresseeUserId : parent.AuthorUserId;
        var targetName = parent.AuthorUserId == userId ? parent.AddresseeName : parent.AuthorName;
        var publicReply = parent.ShowForAll && dto.ShowForAll;
        if (!publicReply && targetId <= 0) throw new InvalidOperationException("مخاطب پاسخ خصوصی مشخص نیست.");
        var reply = new LetterReply
        {
            SourceId = sourceId, ErjaId = parent.ErjaId, ParentReplyId = parent.Id,
            AuthorUserId = userId, AuthorName = await NameAsync(userId, userName),
            AddresseeUserId = targetId, AddresseeName = targetName,
            Text = text, ShowForAll = publicReply, CreatedAt = DateTime.Now,
            RequestKey = RequestKey(dto.RequestId)
        };
        // For a private parent, a readable actor must be one of its two parties.
        // The target above is always the other party, never a caller-supplied ID.
        var existing = await FindRequestAsync(reply);
        if (existing != null) return await ReadWrittenAsync(CheckSame(existing, reply));
        db.Set<LetterReply>().Add(reply);
        if (await SaveAsync(reply, null, null))
            await NotifyAsync(reply, kind, isWorkflowAnswer: false);
        return await ReadWrittenAsync(reply);
    }

    public async Task AddAnswerAsync(int erjaId, AnswerErjaDto dto, int userId, string userName, int? expectedSourceType = null)
    {
        var erja = await db.Erjas.SingleOrDefaultAsync(e => e.ErjaId == erjaId && !e.IsDelete)
            ?? throw new InvalidOperationException("ارجاع پیدا نشد.");
        if (userId <= 0 || erja.ReciverUserId != userId)
            throw new UnauthorizedAccessException("فقط گیرندهٔ ارجاع می‌تواند پاسخ ثبت کند.");
        var type = await db.LetterSources.AsNoTracking().Where(s => s.Id == erja.SourceId && !s.IsDelete)
            .Select(s => s.SourceType).FirstOrDefaultAsync();
        if (expectedSourceType.HasValue && type != expectedSourceType.Value)
            throw new UnauthorizedAccessException("ارجاع در این بخش در دسترس نیست.");
        var kind = type switch { 1 => "inner", 2 => "outgoing", 3 => "incoming", _ => "" };
        if (!(await GetAccessAsync(kind, erja.SourceId, userId)).IsParticipant)
            throw new UnauthorizedAccessException("نامه پیدا نشد یا اجازهٔ ثبت پاسخ ندارید.");
        var text = ValidateText(dto.Answer);
        if (dto.TypeTaeed is < 0 or > 2) throw new InvalidOperationException("نوع اقدام معتبر نیست.");
        if (!dto.ShowForAll && erja.SenderUserId <= 0) throw new InvalidOperationException("فرستندهٔ ارجاع برای پاسخ خصوصی مشخص نیست.");
        var now = DateTime.Now;
        var author = await NameAsync(userId, userName);
        var addressee = await NameAsync(erja.SenderUserId, "");
        var reply = new LetterReply
        {
            SourceId = erja.SourceId, ErjaId = erjaId, AuthorUserId = userId, AuthorName = author,
            AddresseeUserId = erja.SenderUserId, AddresseeName = addressee, Text = text,
            ShowForAll = dto.ShowForAll, TypeTaeed = dto.TypeTaeed, CreatedAt = now,
            RequestKey = RequestKey(dto.RequestId is { } requestId && requestId != Guid.Empty ? requestId : Guid.NewGuid())
        };
        var existing = await FindRequestAsync(reply);
        if (existing != null) { CheckSame(existing, reply); return; }
        // Startup migrates old data. Also preserve an available legacy answer if an
        // old/imported Erja appears later; the unique legacy key handles races.
        LetterReply? legacy = null;
        if (!string.IsNullOrEmpty(erja.Answer) && !await Replies.AnyAsync(r => r.ErjaId == erjaId))
        {
            legacy = new LetterReply
            {
                SourceId = erja.SourceId, ErjaId = erjaId, AuthorUserId = erja.ReciverUserId,
                AddresseeUserId = erja.SenderUserId, AuthorName = author, AddresseeName = addressee,
                Text = erja.Answer, ShowForAll = erja.ShowForAll, TypeTaeed = erja.TypeTaeed,
                CreatedAt = erja.DateAnswer, IsLegacy = true, RequestKey = "legacy:" + erjaId
            };
            db.Set<LetterReply>().Add(legacy);
        }
        db.Set<LetterReply>().Add(reply);
        // Compatibility snapshot only. Every response is also inserted atomically
        // in LetterReplies; public/private changes never rewrite an older row.
        erja.Answer = text; erja.ShowForAll = dto.ShowForAll; erja.TypeTaeed = dto.TypeTaeed;
        erja.DateAnswer = now;
        if (dto.TypeTaeed != 0) erja.DateEmza = now;
        erja.IsReadAnswer = false; erja.ShowMassageAnswer = true;
        if (!erja.IsRead) { erja.IsRead = true; erja.DateRead = now; }
        if (await SaveAsync(reply, erja, legacy))
            await NotifyAsync(reply, kind, isWorkflowAnswer: true);
    }

    private static string ValidateText(string? raw)
    {
        var text = (raw ?? "").Trim();
        if (text.Length == 0) throw new InvalidOperationException("متن پاسخ نمی‌تواند خالی باشد.");
        if (text.Length > 4000) throw new InvalidOperationException("متن پاسخ حداکثر ۴۰۰۰ کاراکتر است.");
        return text;
    }
    private static string RequestKey(Guid id) => "request:" + id.ToString("N");
    private Task<LetterReply?> FindRequestAsync(LetterReply reply) => Replies.AsNoTracking()
        .SingleOrDefaultAsync(r => r.AuthorUserId == reply.AuthorUserId && r.RequestKey == reply.RequestKey);
    private static LetterReply CheckSame(LetterReply existing, LetterReply wanted)
    {
        if (existing.SourceId != wanted.SourceId || existing.ErjaId != wanted.ErjaId || existing.ParentReplyId != wanted.ParentReplyId
            || existing.Text != wanted.Text || existing.ShowForAll != wanted.ShowForAll || existing.TypeTaeed != wanted.TypeTaeed
            || existing.AddresseeUserId != wanted.AddresseeUserId)
            throw new InvalidOperationException("شناسهٔ این درخواست قبلاً برای پاسخ دیگری استفاده شده است.");
        return existing;
    }
    private async Task<bool> SaveAsync(LetterReply reply, Erja? erja, LetterReply? legacy)
    {
        try { await db.SaveChangesAsync(); return true; }
        catch (DbUpdateException)
        {
            // A concurrent, identical request may already have committed. The
            // failed SaveChanges transaction has not changed the compatibility row.
            var existing = await FindRequestAsync(reply);
            if (existing != null)
            {
                CheckSame(existing, reply);
                db.Entry(reply).State = EntityState.Detached;
                if (legacy != null) db.Entry(legacy).State = EntityState.Detached;
                if (erja != null) await db.Entry(erja).ReloadAsync();
                reply.Id = existing.Id;
                return false;
            }
            if (legacy != null && await Replies.AsNoTracking().AnyAsync(r => r.AuthorUserId == legacy.AuthorUserId && r.RequestKey == legacy.RequestKey))
            {
                db.Entry(legacy).State = EntityState.Detached;
                return await SaveAsync(reply, erja, null);
            }
            throw;
        }
    }
    private Task<LetterReplyDto> ReadWrittenAsync(LetterReply reply) => Project(Visible(reply.SourceId, reply.AuthorUserId)
        .Where(r => r.Id == reply.Id), reply.SourceId, reply.AuthorUserId).SingleAsync();
    private async Task<string> NameAsync(int id, string fallback)
    {
        var name = await db.Users.AsNoTracking().Where(u => u.Id == id)
            .Select(u => ((u.FirstName ?? "") + " " + (u.LastName ?? "")).Trim() == ""
                ? u.Username : ((u.FirstName ?? "") + " " + (u.LastName ?? "")).Trim()).FirstOrDefaultAsync();
        name = string.IsNullOrWhiteSpace(name) ? fallback : name;
        return (name ?? "").Length > 300 ? name![..300] : name ?? "";
    }
    private async Task NotifyAsync(LetterReply reply, string kind, bool isWorkflowAnswer)
    {
        var type = SourceType(kind);
        var title = await db.LetterSources.AsNoTracking().Where(s => s.Id == reply.SourceId)
            .Select(s => type == 1 ? s.InnerLetter!.Title : type == 2 ? s.OutgoingLetter!.Title : s.IncomingLetter!.Title).FirstOrDefaultAsync() ?? "";
        var route = kind == "inner" ? "letters" : kind == "outgoing" ? "outgoing-letters" : "incoming-letters";
        // ?reply={id} نامه را روی «همان پاسخ» باز می‌کند (کارتابل وارده/داخلی/صادره هر سه
        // پارامتر را می‌خوانند و گفتگو را تا پیام مقصد اسکرول و هایلایت می‌کنند).
        // پیش‌تر لینک فقط نامه را باز می‌کرد و کاربر باید خودش پیام تازه را در گفتگو پیدا می‌کرد.
        var link = kind == "incoming"
            ? $"incoming-letters?open={reply.SourceId}&reply={reply.Id}"
            : $"{route}/view/{reply.SourceId}?reply={reply.Id}";
        var action = reply.TypeTaeed switch { 1 => " (تایید شد ✅)", 2 => " (رد شد ❌)", _ => "" };
        // Never broadcast the text. Only the server-resolved conversation addressee
        // receives it; global change events contain the module key, not the message.
        if (reply.AddresseeUserId > 0 && reply.AddresseeUserId != reply.AuthorUserId)
            await notify.SendAsync(reply.AddresseeUserId, $"پاسخ {(isWorkflowAnswer ? "به ارجاع" : "نامه")}: {title}{action}", reply.Text, reply.AuthorName, "پاسخ ارجاع", link);
        await notify.BroadcastChangedAsync(route);
    }
}
