using System.Text.Json;
using Inventory.Api.Data;
using Inventory.Shared.Dtos.Moadian;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services.Moadian;

/// <summary>
/// صورتحساب تجمیعی روزانه (فاز ۴).
/// <para>
/// قاعدهٔ اصلی: هیچ ردیفی میانگین‌گیری یا بازتوزیع نمی‌شود. ردیف‌های اعضا فقط وقتی با هم
/// جمع می‌شوند که «شناسهٔ کالا/خدمت، کد واحد، قیمت واحد و نرخ ارزش افزوده» یکسان باشد؛
/// چون مؤدیان اصرار دارد <c>amount = quantity × unitPrice</c>.
/// </para>
/// </summary>
public static class MoadianAggregateService
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// روز مؤثر تجمیع: اگر از ساعت بستن گذشته باشیم، فاکتورهای تازه به روز بعد می‌روند
    /// (همان قاعده‌ای که در ADR-6 تثبیت شد).
    /// </summary>
    public static DateTime EffectiveBatchDate(DateTime now, int closeHour)
    {
        var hour = Math.Clamp(closeHour, 0, 23);
        return now.TimeOfDay < TimeSpan.FromHours(hour) ? now.Date : now.Date.AddDays(1);
    }

    // ==================== عضویت در بسته ====================

    /// <summary>
    /// همهٔ رکوردهای «در انتظار بستهٔ تجمیعی» شرکت را به بستهٔ باز همان روز وصل می‌کند.
    /// اگر بسته‌ای نبود، ساخته می‌شود. خروجی: تعداد رکوردهای وصل‌شده.
    /// </summary>
    public static async Task<int> AssignAwaitingRowsAsync(AppDbContext db, MoadianSettings settings, int? companyId)
    {
        var rows = await db.MoadianOutbox
            .Where(o => o.Status == MoadianShopOutbox.StatusAwaitingAggregate && o.AggregateBatchId == null &&
                        (companyId == null || o.CompanyId == companyId))
            .OrderBy(o => o.Id).Take(500).ToListAsync();
        if (rows.Count == 0) return 0;

        var batchDate = EffectiveBatchDate(DateTime.Now, settings.BatchCloseHour);
        var touched = 0;

        foreach (var group in rows.GroupBy(r => r.CpInfoId))
        {
            var batch = await GetOrCreateOpenBatchAsync(db, companyId, group.Key, batchDate, settings);
            foreach (var row in group)
            {
                row.AggregateBatchId = batch.Id;
                touched++;
            }
            await db.SaveChangesAsync();
            await RebuildAsync(db, batch);
        }
        return touched;
    }

    /// <summary>بستهٔ باز همان (شرکت، خدمات‌دهنده، روز) را برمی‌گرداند یا می‌سازد.</summary>
    public static async Task<MoadianAggregateBatch> GetOrCreateOpenBatchAsync(
        AppDbContext db, int? companyId, int? cpInfoId, DateTime batchDate, MoadianSettings settings)
    {
        var day = batchDate.Date;
        var batch = await db.MoadianAggregateBatches
            .Where(b => b.CompanyId == companyId && b.CpInfoId == cpInfoId && b.BatchDate == day &&
                        (b.Status == MoadianBatchStatus.Open || b.Status == MoadianBatchStatus.Closed))
            .OrderByDescending(b => b.Id).FirstOrDefaultAsync();

        if (batch is not null) return batch;

        batch = new MoadianAggregateBatch
        {
            CompanyId = companyId,
            CpInfoId = cpInfoId,
            BatchDate = day,
            PatternCode = settings.AggregatePattern,
            Status = MoadianBatchStatus.Open,
            CreatedAt = DateTime.Now
        };
        db.MoadianAggregateBatches.Add(batch);
        await db.SaveChangesAsync();
        return batch;
    }

    // ==================== ساخت ردیف‌های تجمیعی ====================

    /// <summary>ردیف‌های بسته را از روی اعضا بازمی‌سازد (گروه‌بندی بدون میانگین‌گیری).</summary>
    public static async Task<MoadianDraftInvoice?> RebuildAsync(AppDbContext db, MoadianAggregateBatch batch)
    {
        var members = await db.MoadianOutbox
            .Where(o => o.AggregateBatchId == batch.Id &&
                        (o.Status == MoadianShopOutbox.StatusAwaitingAggregate ||
                         o.Status == MoadianShopOutbox.StatusSent))
            .OrderBy(o => o.Id).ToListAsync();

        batch.RowCount = members.Count;
        if (members.Count == 0)
        {
            batch.LineCount = 0;
            batch.TotalAmount = 0;
            batch.LinesJson = null;
            await db.SaveChangesAsync();
            return null;
        }

        var draft = await BuildBatchDraftAsync(db, batch, members);
        if (draft is null) return null;

        batch.LineCount = draft.Lines.Count;
        batch.TotalAmount = draft.TotalPayable;
        batch.LinesJson = JsonSerializer.Serialize(draft, JsonOpts);
        await db.SaveChangesAsync();
        return draft;
    }

    /// <summary>ساخت پیش‌نویس تجمیعی از payload اعضا (بدون نوشتن در دیتابیس).</summary>
    private static async Task<MoadianDraftInvoice?> BuildBatchDraftAsync(
        AppDbContext db, MoadianAggregateBatch batch, List<MoadianOutbox> members)
    {
        var settings = await MoadianShopSettingsStore.GetAsync(db, batch.CompanyId ?? db.ActiveCompanyId);
        var cpInfo = await db.CPInfos.FirstOrDefaultAsync(c => !c.IsDelete && c.Id == batch.CpInfoId)
                     ?? await db.CPInfos.Where(c => !c.IsDelete && c.CompanyId == batch.CompanyId)
                         .OrderBy(c => c.Id).FirstOrDefaultAsync();
        if (cpInfo is null) return null;

        var sourceLines = new List<MoadianDraftLine>();
        foreach (var member in members)
        {
            MoadianDraftInvoice? memberDraft = null;
            if (!string.IsNullOrWhiteSpace(member.PayloadJson))
            {
                try { memberDraft = JsonSerializer.Deserialize<MoadianDraftInvoice>(member.PayloadJson!, JsonOpts); }
                catch { memberDraft = null; }
            }
            if (memberDraft is null || memberDraft.Lines.Count == 0)
                memberDraft = await MoadianQueueValidation.PreviewAsync(db, member, MoadianShopSettingsStore.ModeAggregate);

            if (memberDraft is null) continue;
            // فقط ردیف‌هایی که خودشان ایراد مسدودکننده ندارند به بسته می‌روند.
            if (memberDraft.Issues.Any(i => i.IsError)) continue;
            sourceLines.AddRange(memberDraft.Lines);
        }

        if (sourceLines.Count == 0) return null;

        // ---------- گروه‌بندی: (شناسهٔ کالا، واحد، قیمت واحد، نرخ ارزش افزوده) ----------
        var grouped = sourceLines
            .GroupBy(l => new { l.Irc, l.UnitCode, l.UnitPrice, l.VatRate })
            .Select(g =>
            {
                var quantity = g.Sum(x => x.Quantity);
                var fee = g.Key.UnitPrice;
                var prdis = Round0(quantity * fee);
                var adis = g.Sum(x => x.AfterDiscount);
                if (adis > prdis) adis = prdis;
                var dis = prdis - adis;
                var vam = Round0(adis * g.Key.VatRate / 100m);
                return new MoadianDraftLine
                {
                    ProductId = g.First().ProductId,
                    GoodsOrServiceId = g.Select(x => x.GoodsOrServiceId).FirstOrDefault(x => x is > 0),
                    Irc = g.Key.Irc,
                    Name = g.First().Name,
                    UnitCode = g.Key.UnitCode,
                    Quantity = quantity,
                    UnitPrice = fee,
                    BeforeDiscount = prdis,
                    Discount = dis,
                    AfterDiscount = adis,
                    VatRate = g.Key.VatRate,
                    VatAmount = vam,
                    Total = adis + vam,
                    UsedGenericServiceCode = g.Any(x => x.UsedGenericServiceCode)
                };
            })
            .OrderBy(l => l.Irc).ThenBy(l => l.UnitPrice)
            .ToList();

        var fiscal = await db.FiscalYears
            .Where(f => !f.IsDelete && f.CpInfo == cpInfo.Id && f.StartDate <= batch.BatchDate && f.EndDate >= batch.BatchDate)
            .OrderByDescending(f => f.Id).FirstOrDefaultAsync();

        var maxNumber = await db.Invoices.Where(i => !i.IsDelete && i.CpInfo == cpInfo.Id)
            .MaxAsync(i => i.InvoiceNumber);

        var draft = new MoadianDraftInvoice
        {
            TransactionId = 0,
            ShopNumber = null,
            Date = batch.BatchDate,
            Subject = "فروش تجمیعی",
            CpInfoId = cpInfo.Id,
            CpInfoName = cpInfo.PersianName,
            SellerEconomicCode = cpInfo.EconomicNumber,
            FiscalYearTitle = fiscal?.Title,
            NumberInvoice = (maxNumber ?? 0) + 1,
            CustomerId = null,
            BuyerName = "مصرف‌کنندهٔ نهایی (تجمیعی)",
            BuyerEconomicCode = null,
            BuyerNationalId = null,
            BuyerPersonType = null,
            BuyerPostalCode = null,
            InvoiceType = 1,
            PaymentType = "نقدی",
            SettlementType = 1,
            Description = $"صورتحساب تجمیعی {members.Count} سند فروشگاهی روز {batch.BatchDate:yyyy-MM-dd}",
            SubmissionMode = MoadianShopSettingsStore.ModeAggregate,
            Lines = grouped
        };

        draft.TotalBeforeDiscount = grouped.Sum(l => l.BeforeDiscount);
        draft.TotalDiscount = grouped.Sum(l => l.Discount);
        draft.TotalAfterDiscount = grouped.Sum(l => l.AfterDiscount);
        draft.TotalVat = grouped.Sum(l => l.VatAmount);
        draft.TotalPayable = grouped.Sum(l => l.Total);
        draft.ShopAmount = members.Sum(m => m.InvoiceAmount ?? 0);
        draft.UsedGenericServiceCode = grouped.Any(l => l.UsedGenericServiceCode);

        if (!settings.AggregatePattern.HasValue)
            draft.Issues.Add(new MoadianValidationIssue
            {
                Code = MoadianPayloadBuilder.IssueAggregatePattern,
                Severity = "Error",
                Message = "کد الگوی صورتحساب تجمیعی (inp) در تنظیمات تعیین نشده است؛ تا تأیید کارپوشه ارسال انجام نمی‌شود."
            });

        if (Math.Abs(draft.TotalPayable - draft.ShopAmount) >= 1m)
            draft.Issues.Add(new MoadianValidationIssue
            {
                Code = MoadianPayloadBuilder.IssueInvoiceAmount,
                Severity = "Warning",
                Message = $"جمع بستهٔ تجمیعی {draft.TotalPayable:N0} ریال و جمع اسناد فروشگاهی {draft.ShopAmount:N0} ریال است."
            });

        draft.IsReady = draft.Issues.All(i => !i.IsError);
        return draft;
    }

    // ==================== بستن بسته ====================

    /// <summary>بستن یک بسته: ردیف‌ها ساخته و وضعیت «بسته‌شده» می‌شود.</summary>
    public static async Task<MoadianDraftInvoice?> CloseBatchAsync(AppDbContext db, MoadianAggregateBatch batch)
    {
        if (batch.Status is MoadianBatchStatus.Sent or MoadianBatchStatus.Sending or MoadianBatchStatus.Cancelled)
            return null;

        var settings = await MoadianShopSettingsStore.GetAsync(db, batch.CompanyId ?? db.ActiveCompanyId);
        batch.PatternCode = settings.AggregatePattern;
        var draft = await RebuildAsync(db, batch);

        batch.Status = MoadianBatchStatus.Closed;
        batch.ClosedAt = DateTime.Now;
        await db.SaveChangesAsync();
        return draft;
    }

    /// <summary>
    /// بسته‌هایی که وقت بستنشان رسیده است (گذشتِ ساعت بستن از روز بسته) را می‌بندد.
    /// </summary>
    public static async Task<int> CloseDueBatchesAsync(AppDbContext db, DateTime now)
    {
        var settingsByCompany = await db.MoadianSettings.AsNoTracking().ToListAsync();
        // فاز ۶: در حالت «ارسال با دکمه» هیچ بسته‌ای خودکار بسته نمی‌شود؛ کاربر خودش می‌بندد.
        var manualCompanies = settingsByCompany
            .Where(s => s.SendMode == MoadianShopSettingsStore.SendManual)
            .Select(s => s.CompanyId ?? 0)
            .ToHashSet();
        var closeHourByCompany = settingsByCompany
            .GroupBy(s => s.CompanyId ?? db.ActiveCompanyId ?? 0)
            .ToDictionary(g => g.Key, g => Math.Clamp(g.First().BatchCloseHour, 0, 23));

        var open = await db.MoadianAggregateBatches
            .Where(b => b.Status == MoadianBatchStatus.Open).ToListAsync();

        var closed = 0;
        foreach (var batch in open)
        {
            if (manualCompanies.Contains(batch.CompanyId ?? 0)) continue;
            var hour = closeHourByCompany.TryGetValue(batch.CompanyId ?? 0, out var h) ? h : 23;
            var deadline = batch.BatchDate.Date.AddHours(hour);
            if (now < deadline) continue;
            await CloseBatchAsync(db, batch);
            closed++;
        }
        return closed;
    }

    // ==================== ارسال بسته ====================

    /// <summary>ارسال یک بستهٔ بسته‌شده به مؤدیان (یک صورتحساب واحد).</summary>
    public static async Task<MoadianShopSendResult> SendBatchAsync(AppDbContext db, MoadianAggregateBatch batch)
    {
        try
        {
            var settings = await MoadianShopSettingsStore.GetAsync(db, batch.CompanyId ?? db.ActiveCompanyId);
            if (!settings.SenderEnabled)
                return MoadianShopSendResult.Skip("ارسال به مؤدیان برای این شرکت خاموش است.");
            if (!settings.AggregatePattern.HasValue)
                return MoadianShopSendResult.Skip("کد الگوی صورتحساب تجمیعی (inp) در تنظیمات تعیین نشده است.");
            if (batch.Status is MoadianBatchStatus.Sent or MoadianBatchStatus.Sending)
                return MoadianShopSendResult.Skip("این بسته در وضعیت پایانی است.");

            if (batch.Status == MoadianBatchStatus.Open)
            {
                await CloseBatchAsync(db, batch);
                if (batch.Status != MoadianBatchStatus.Closed)
                    return MoadianShopSendResult.Skip("بستن بسته انجام نشد.");
            }

            MoadianDraftInvoice? draft = null;
            if (!string.IsNullOrWhiteSpace(batch.LinesJson))
            {
                try { draft = JsonSerializer.Deserialize<MoadianDraftInvoice>(batch.LinesJson!, JsonOpts); }
                catch { draft = null; }
            }
            draft ??= await RebuildAsync(db, batch);
            if (draft is null || draft.Lines.Count == 0)
                return MoadianShopSendResult.Skip("بسته هیچ ردیف قابل ارسالی ندارد.");

            batch.PatternCode = settings.AggregatePattern;
            draft.IsReady = draft.Issues.All(i => !i.IsError);
            if (!draft.IsReady)
                return MoadianShopSendResult.Skip(string.Join(" • ",
                    draft.Issues.Where(i => i.IsError).Take(3).Select(i => i.Message)));

            var cpInfo = await db.CPInfos.FirstOrDefaultAsync(c => !c.IsDelete && c.Id == batch.CpInfoId);
            if (cpInfo is null) return MoadianShopSendResult.Skip("خدمات‌دهندهٔ مؤدیان بسته یافت نشد.");

            var connection = await db.ConnectInfos.Where(c => !c.IsDelete && c.CpInfo == cpInfo.Id)
                .OrderByDescending(c => c.Id).FirstOrDefaultAsync();
            if (connection is null || string.IsNullOrWhiteSpace(connection.TaxMemoryID) ||
                string.IsNullOrWhiteSpace(connection.PrivateKeyPath) || string.IsNullOrWhiteSpace(connection.WebServiceAddress))
                return MoadianShopSendResult.Skip("اطلاعات اتصال این شرکت کامل نیست.");

            var keyPath = MoadianKeyPath.Resolve(cpInfo.PersianName, cpInfo.Id, connection.PrivateKeyPath!);
            if (!System.IO.File.Exists(keyPath))
                return MoadianShopSendResult.Skip("فایل کلید خصوصی روی سرور یافت نشد.");

            var invoice = await EnsureBatchInvoiceAsync(db, batch, cpInfo, draft, connection.TaxMemoryID!);
            if (invoice is null) return MoadianShopSendResult.Skip("ساخت رکورد صورتحساب تجمیعی ناموفق بود.");

            batch.Status = MoadianBatchStatus.Sending;
            await db.SaveChangesAsync();

            var result = await MoadianShopSender.SendDraftAsync(db, invoice, cpInfo, connection, keyPath, draft,
                new MoadianSendOptions { Inp = settings.AggregatePattern.Value, Ins = 1 });

            if (result.Success)
            {
                batch.Status = MoadianBatchStatus.Sent;
                batch.SentAt = DateTime.Now;
                batch.TaxId = result.TaxId;
                batch.ReferenceId = result.ReferenceId;
                batch.MoadianInvoiceId = invoice.Id;
                batch.Attempts += 1;
                batch.LastError = null;

                var members = await db.MoadianOutbox.Where(o => o.AggregateBatchId == batch.Id).ToListAsync();
                foreach (var member in members)
                {
                    member.Status = MoadianShopOutbox.StatusSent;
                    member.TaxId = result.TaxId;
                    member.ReferenceId = result.ReferenceId;
                    member.SentAt = DateTime.Now;
                    member.LastError = null;
                    member.MoadianInvoiceId = invoice.Id;
                    var txn = await db.Transactions.FirstOrDefaultAsync(t => t.Id == member.SourceId);
                    if (txn is not null)
                    {
                        txn.MoadianStatus = MoadianShopOutbox.StatusSent;
                        txn.MoadianInvoiceId = invoice.Id;
                    }
                }
                await db.SaveChangesAsync();
                return result;
            }

            // ---------- ناموفق ----------
            batch.Attempts += 1;
            batch.LastError = result.Message.Length <= 1000 ? result.Message : result.Message[..999] + "…";
            batch.Status = !result.Retryable || batch.Attempts >= Math.Max(1, settings.MaxAttempts)
                ? MoadianBatchStatus.Failed
                : MoadianBatchStatus.Closed;      // بسته‌شده می‌ماند تا چرخهٔ بعد دوباره تلاش کند
            await db.SaveChangesAsync();
            return result;
        }
        catch (Exception ex)
        {
            return MoadianShopSendResult.Fail($"خطای غیرمنتظره در ارسال بستهٔ تجمیعی: {ex.Message}", true);
        }
    }

    /// <summary>رکورد صورتحساب مؤدیان برای بسته (کلید یکتا: CpInfo + ImportReference).</summary>
    private static async Task<Invoice?> EnsureBatchInvoiceAsync(
        AppDbContext db, MoadianAggregateBatch batch, CpInfo cpInfo, MoadianDraftInvoice draft, string taxMemoryId)
    {
        if (batch.MoadianInvoiceId is int existingId)
        {
            var existing = await db.Invoices.FirstOrDefaultAsync(i => i.Id == existingId && !i.IsDelete);
            if (existing is not null) return existing;
        }

        var importReference = $"SHOPBATCH-{batch.Id}";
        var previous = await db.Invoices.FirstOrDefaultAsync(i => !i.IsDelete && i.CpInfo == cpInfo.Id
                                                                 && i.ImportReference == importReference);
        if (previous is not null)
        {
            batch.MoadianInvoiceId = previous.Id;
            await db.SaveChangesAsync();
            return previous;
        }

        var fiscalYearId = await db.FiscalYears
            .Where(f => !f.IsDelete && f.CpInfo == cpInfo.Id && f.StartDate <= batch.BatchDate && f.EndDate >= batch.BatchDate)
            .OrderByDescending(f => f.Id).Select(f => (int?)f.Id).FirstOrDefaultAsync();

        var invoice = new Invoice
        {
            CustomerId = null,                     // تجمیعی خریدار مشخص ندارد
            CpInfo = cpInfo.Id,
            FiscalYearId = fiscalYearId,
            InvoiceNumber = draft.NumberInvoice,
            TypePattern = 1,
            DateOrder = DateOnly.FromDateTime(batch.BatchDate),
            PaymentType = "نقدی",
            Description = draft.Description,
            StatusSentToSystem = "0",
            ShowButtons = false,
            Subject = "تجمیعی",
            IsArticle9 = false,
            TaxMemoryID = taxMemoryId,
            ImportReference = importReference
        };
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();

        db.InvoiceItems.AddRange(draft.Lines.Select(line => new InvoiceItem
        {
            InvoiceId = invoice.Id,
            GoodsOrServicesId = line.GoodsOrServiceId ?? 0,
            UniqueIdentifier = line.Irc,
            Count = line.Quantity,
            PriceUnit = line.UnitPrice,
            Discount = line.Discount,
            ValueAddedPercentage = (int)line.VatRate
        }));
        await db.SaveChangesAsync();

        batch.MoadianInvoiceId = invoice.Id;
        await db.SaveChangesAsync();
        return invoice;
    }

    private static decimal Round0(decimal value) => Math.Round(value, 0, MidpointRounding.AwayFromZero);
}
