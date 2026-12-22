using Inventory.Api.Data;
using Inventory.Api.Services.Office.Outgoing;
using Inventory.Shared;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

// Run with: dotnet run --project inventory/tests/OutgoingReceiverOrgs
// Personal destination-organization list of the outgoing-letter form, on real SQLite.
const int Ali = 11, Sara = 12;
await using var connection = new SqliteConnection("Data Source=:memory:");
await connection.OpenAsync();
await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
var orgs = new OutgoingReceiverOrgService(db);

// The table is created by the startup schema, exactly as on an existing database.
await OutgoingReceiverOrgSchemaV1.EnsureAsync(db);
var bank = await orgs.AddAsync("  بانک   ملي ايران ", Ali);
await OutgoingReceiverOrgSchemaV1.EnsureAsync(db);
Check(bank.Title == "بانک ملي ايران", "extra spaces are removed from the saved name");
Check((await orgs.GetMineAsync(Ali)).Single().Id == bank.Id, "creating the schema again keeps the saved rows");

Check((await orgs.GetMineAsync(Sara)).Count == 0, "another user does not see the organization");
Check((await orgs.AddAsync("بانک ملی ایران", Ali)).Id == bank.Id, "Arabic and Persian letters do not create a duplicate");
Check((await orgs.AddAsync("بانک\u200cملی ایران", Ali)).Id == bank.Id, "a half-space does not create a duplicate");
var social = await orgs.AddAsync("ادارهٔ کل تأمین اجتماعی", Ali);
Check((await orgs.AddAsync("اداره کل تامین اجتماعی", Ali)).Id == social.Id, "hamza and diacritics do not create a duplicate");
await orgs.DeleteAsync(social.Id, Ali);
var hers = await orgs.AddAsync("بانک ملی ایران", Sara);
Check(hers.Id != bank.Id, "the same organization is a separate row for another user");

await Fails(() => orgs.DeleteAsync(bank.Id, Sara), "another user cannot delete the row");
Check((await orgs.GetMineAsync(Ali)).Count == 1, "the row is still there after the refused delete");
await orgs.DeleteAsync(bank.Id, Ali);
Check((await orgs.GetMineAsync(Ali)).Count == 0 && (await orgs.GetMineAsync(Sara)).Count == 1, "deleting affects only the owner's list");

await Fails(() => orgs.AddAsync(" \t ", Ali), "a blank name is rejected");
await Fails(() => orgs.AddAsync("\u200c\u200f", Ali), "a name made only of invisible characters is rejected");
await Fails(() => orgs.AddAsync(new string('ا', 251), Ali), "a name longer than the letter column is rejected");
Check((await orgs.AddAsync(new string('ا', 250), Ali)).Title.Length == 250, "the longest name a letter can store is accepted");

// Another tab saves the same name after the duplicate check and before this insert.
db.BeforeSave = () => db.Database.ExecuteSqlAsync($"INSERT INTO OutgoingReceiverOrgs (UserId, Title) VALUES ({Ali}, 'وزارت نیرو')");
var raced = await orgs.AddAsync("وزارت نیرو", Ali);
Check((await orgs.GetMineAsync(Ali)).Single(o => o.Title == "وزارت نیرو").Id == raced.Id, "a simultaneous save returns the row that won");

// The form filters its suggestions with the same key.
foreach (var (typed, saved) in new[] { ("تامین", "سازمان تأمین اجتماعی"), ("اداره کل", "ادارهٔ کل مالیات"), ("موسسه اموزش", "مؤسسه آموزش عالی"),
    ("برق منطقه ای", "شرکت برق منطقه‌ای"), ("منطقه ۱۲", "شهرداری منطقه 12"), ("شرکت آب", "\u200fشركت آب"), ("snapp", "Snapp") })
    Check(Fa.SearchKey(saved).Contains(Fa.SearchKey(typed)), $"typing «{typed}» finds «{saved}»");
Check(!Fa.SearchKey("بانک ملی").Contains(Fa.SearchKey("بانک ملت")), "different names stay different");

Console.WriteLine("ALL OUTGOING RECEIVER-ORGANIZATION CHECKS PASSED.");

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("FAIL: " + message);
    Console.WriteLine("PASS: " + message);
}

static async Task Fails(Func<Task> action, string message)
{
    var failed = false;
    try { await action(); } catch (Exception) { failed = true; }
    Check(failed, message);
}

namespace Inventory.Api.Data
{
    public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
    {
        public DbSet<OutgoingReceiverOrg> OutgoingReceiverOrgs => Set<OutgoingReceiverOrg>();
        public Func<Task>? BeforeSave { get; set; }

        public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (BeforeSave is { } hook) { BeforeSave = null; await hook(); }
            return await base.SaveChangesAsync(cancellationToken);
        }
    }
}
