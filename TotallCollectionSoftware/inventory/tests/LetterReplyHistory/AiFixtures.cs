using Inventory.Api.Data;

// The real AI catalog/explorer and text/date utilities are linked. Unrelated catalog
// CLR types are name-only shells; none is registered in the relational test model.
namespace Inventory.Api.Data
{
    public sealed class AccAccount { }
    public sealed class AccVoucher { }
    public sealed class AccVoucherLine { }
    public sealed class AttendanceRecord { }
    public sealed class FaAttLeave { }
    public sealed class FaAttLeaveBalance { }
    public sealed class FaAttMission { }
    public sealed class FaComTicket { }
    public sealed class FaPayLoan { }
    public sealed class FacInvoice { }
    public sealed class FacInvoiceLine { }
    public sealed class HrContract { }
    public sealed class HrEmployee { public int Id { get; set; } public int? SystemUserId { get; set; } }
    public sealed class MeetingMinutes { }
    public sealed class MeetingMinutesItem { }
    public sealed class Party { }
    public sealed class Product { }
    public sealed class ProjectEntryExit { }
    public sealed class ReportWork { }
    public sealed class TrsAccount { }
    public sealed class TrsCheque { }
    public sealed class TrsVoucher { }
    public sealed class Warehouse { }
}
namespace Inventory.Api.Services.Ai
{
    // Fixture permissions deliberately grant ViewAll both to an unrelated ordinary
    // manager (6) and unrelated legacy administrator (5). These tests exercise the
    // actual explorer/query redaction, not the deployed AI permission resolver.
    public static class AiAccessHelper
    {
        public static Task<bool> UserHasAsync(AppDbContext db, int userId, string module, string action,
            string? legacyRole, CancellationToken ct = default)
        {
            if (module != "InnerLetters" || action is not ("Read" or "ViewAll"))
                throw new InvalidOperationException("Unexpected AI permission scope");
            return Task.FromResult(action == "Read" ? userId is >= 1 and <= 6 : userId is 5 or 6);
        }
    }
    public static class AiLeaveHelper
    {
        public static DateTime? ParseFaDate(string? raw, DateTime today)
            => throw new InvalidOperationException("Unrelated AI leave/date parsing");
    }
}
