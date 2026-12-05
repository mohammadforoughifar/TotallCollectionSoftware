using System.Data.Common;
using System.Security.Claims;
using Inventory.Api.Controllers.Office;
using Inventory.Api.Data;
using Inventory.Api.Hubs;
using Inventory.Api.Services;
using Inventory.Shared.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Inventory.Api.Data
{
    // Restricted relational model. Production entities, history mapping, service,
    // incoming detail, circulation, RBAC base and conversation controller are linked.
    public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
    {
        public int HiddenSourceId { get; set; }
        public DbSet<User> Users => Set<User>();
        public DbSet<LetterSource> LetterSources => Set<LetterSource>();
        public DbSet<InnerLetter> InnerLetters => Set<InnerLetter>();
        public DbSet<OutgoingLetter> OutgoingLetters => Set<OutgoingLetter>();
        public DbSet<OutgoingLetterSigner> OutgoingLetterSigners => Set<OutgoingLetterSigner>();
        public DbSet<IncomingLetter> IncomingLetters => Set<IncomingLetter>();
        public DbSet<Erja> Erjas => Set<Erja>();
        public DbSet<LetterReply> LetterReplies => Set<LetterReply>();
        public DbSet<Amalgar> Amalgars => Set<Amalgar>();
        public DbSet<LetterBayegani> LetterBayeganis => Set<LetterBayegani>();
        public DbSet<RelatedLetter> RelatedLetters => Set<RelatedLetter>();
        public DbSet<AppAttachment> AppAttachments => Set<AppAttachment>();
        public DbSet<LetterNumberReservation> LetterNumberReservations => Set<LetterNumberReservation>();
        public DbSet<UserRole> UserRoles => Set<UserRole>();
        public DbSet<Role> Roles => Set<Role>();
        public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
        public DbSet<Permission> Permissions => Set<Permission>();
        public DbSet<HrEmployee> HrEmployees => throw new InvalidOperationException("Unrelated HR query");
        public DbSet<UnusedWorkOrder> WorkOrders => throw new InvalidOperationException("Unrelated work-order query");
        public DbSet<UnusedNotification> AppNotifications => throw new InvalidOperationException("Unrelated notification query");
        protected override void OnModelCreating(ModelBuilder m)
        {
            m.Entity<User>().Ignore(x => x.ShiftGroup);
            m.Ignore<ShiftGroup>(); m.Ignore<UnusedWorkOrder>(); m.Ignore<UnusedNotification>(); m.Ignore<HrEmployee>();
            m.Entity<User>().Property(x => x.Id).ValueGeneratedNever();
            m.Entity<LetterSource>().HasQueryFilter(s => s.Id != HiddenSourceId);
            m.Entity<InnerLetter>().HasOne(x => x.Source).WithOne(x => x.InnerLetter).HasForeignKey<InnerLetter>(x => x.Id);
            m.Entity<InnerLetter>().HasOne(x => x.Creator).WithMany().HasForeignKey(x => x.CreatorUserId);
            m.Entity<OutgoingLetter>().HasOne(x => x.Source).WithOne(x => x.OutgoingLetter).HasForeignKey<OutgoingLetter>(x => x.Id);
            m.Entity<OutgoingLetter>().HasOne(x => x.Creator).WithMany().HasForeignKey(x => x.CreatorUserId);
            m.Entity<OutgoingLetter>().Ignore(x => x.Signers);
            m.Entity<OutgoingLetterSigner>().HasOne(x => x.Source).WithMany(x => x.OutgoingSigners).HasForeignKey(x => x.SourceId);
            m.Entity<OutgoingLetterSigner>().HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
            m.Entity<IncomingLetter>().HasOne(x => x.Source).WithOne(x => x.IncomingLetter).HasForeignKey<IncomingLetter>(x => x.Id);
            m.Entity<Erja>().HasKey(x => x.ErjaId);
            m.Entity<Erja>().HasOne(x => x.Source).WithMany(x => x.Erjas).HasForeignKey(x => x.SourceId);
            m.Entity<Erja>().HasOne(x => x.UserSender).WithMany().HasForeignKey(x => x.SenderUserId);
            m.Entity<Erja>().HasOne(x => x.UserReciver).WithMany().HasForeignKey(x => x.ReciverUserId);
            m.Entity<Erja>().HasOne(x => x.Amalgar).WithMany(x => x.Erjas).HasForeignKey(x => x.AmalgarId);
            m.Entity<Amalgar>().HasKey(x => x.AmalgarId);
            m.Entity<LetterBayegani>().HasKey(x => x.BayeganiId);
            m.Entity<RelatedLetter>().HasOne(x => x.Letter).WithMany(x => x.RelatedLetters).HasForeignKey(x => x.LetterId);
            m.Entity<RelatedLetter>().HasOne(x => x.RelateLetter).WithMany(x => x.RelatedToLetters).HasForeignKey(x => x.RelateLetterId);
            m.Entity<UserRole>().HasKey(x => new { x.UserId, x.RoleId });
            m.Entity<RolePermission>().HasKey(x => new { x.RoleId, x.PermissionId });
            LetterReplySchemaV1.Configure(m);
        }
    }
    public sealed class ShiftGroup { }
    public sealed class UnusedWorkOrder { public string SourceModule { get; set; } = ""; public int? SourceId { get; set; } }
    public sealed class UnusedNotification { public int UserId { get; set; } public string? FormName { get; set; } public string? Link { get; set; } }
}
namespace Inventory.Api.Hubs
{
    // Same signature as NotifyHub.cs; no real transport or production notifications.
    public interface INotifyService
    {
        Task SendAsync(int userId, string title, string? body, string fromName, string formName, string? link, int? companyId = null);
        Task SendManyAsync(IEnumerable<int> userIds, string title, string? body, string fromName, string formName, string? link, int? companyId = null);
        Task SendToRoleAsync(string roleName, string title, string? body, string fromName, string formName, string? link, int? companyId = null);
        Task BroadcastChangedAsync(string scope);
    }
}
namespace Inventory.Api.Services
{
    public sealed class FileStore { public long Size(string path) => throw new InvalidOperationException("Unexpected file read: " + path); }
    public interface ILetterGroupService
    {
        Task<bool> CheckGroupIdsAsync(IEnumerable<int> ids);
        Task<List<int>> ExpandToUserIdsAsync(IEnumerable<int> ids);
    }
    public interface ILetterStratureService
    { Task<string?> TotalNumberAsync(int number, int typeForm, DateTime? date = null, int? sematId = null, int? userId = null); }
}
namespace Inventory.Api.Services.Core { public static class TehranClock { public static DateTime Now() => new(2026, 11, 21); } }
namespace Inventory.Api.Services.DocArchive
{
    public static class DocArchiveAuthorization
    { public static Task<bool> IsManagerAsync(AppDbContext db, int userId, bool admin) => throw new InvalidOperationException("Unrelated document permissions"); }
    public static class DocArchiveAccessProbe
    { public static Task<bool> AnyAsync(AppDbContext db, int userId) => throw new InvalidOperationException("Unrelated document permissions"); }
}
namespace LetterReplyTests
{
    public sealed record Notice(int UserId, string? Text, string? Link);
    public sealed class Notifications : INotifyService
    {
        public List<Notice> Sent { get; } = new();
        public List<string> Broadcasts { get; } = new();
        public bool FailSend { get; set; }
        public Task SendAsync(int userId, string title, string? body, string fromName, string formName, string? link, int? companyId = null)
        { if (FailSend) throw new InvalidOperationException("Synthetic transport failure after commit"); Sent.Add(new(userId, body, link)); return Task.CompletedTask; }
        public Task SendManyAsync(IEnumerable<int> userIds, string title, string? body, string fromName, string formName, string? link, int? companyId = null) => throw new InvalidOperationException("Unexpected multicast");
        public Task SendToRoleAsync(string roleName, string title, string? body, string fromName, string formName, string? link, int? companyId = null) => throw new InvalidOperationException("Unexpected private broadcast");
        public Task BroadcastChangedAsync(string scope) { Broadcasts.Add(scope); return Task.CompletedTask; }
    }
    public sealed class NoGroups : ILetterGroupService
    {
        public Task<bool> CheckGroupIdsAsync(IEnumerable<int> ids) => throw new InvalidOperationException("Unexpected group operation");
        public Task<List<int>> ExpandToUserIdsAsync(IEnumerable<int> ids) => throw new InvalidOperationException("Unexpected group operation");
    }
    public sealed class NoNumbering : ILetterStratureService
    { public Task<string?> TotalNumberAsync(int number, int typeForm, DateTime? date = null, int? sematId = null, int? userId = null) => throw new InvalidOperationException("Unexpected numbering"); }
    public sealed class SqlLog : DbCommandInterceptor
    {
        public List<string> Commands { get; } = new();
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand c, CommandEventData data, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
        { Commands.Add(c.CommandText); return base.ReaderExecutingAsync(c, data, result, ct); }
    }
    public sealed class Harness : IAsyncDisposable
    {
        public SqliteConnection Connection { get; }
        public AppDbContext Db { get; }
        public Notifications Notify { get; } = new();
        public SqlLog Sql { get; } = new();
        public LetterReplyService Service { get; }
        public ErjaService Erja { get; }
        public IncomingLetterService Incoming { get; }
        public Harness(string connectionString = "Data Source=:memory:")
        {
            Connection = new(connectionString);
            Connection.Open();
            Db = new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(Connection).AddInterceptors(Sql).Options);
            Service = new(Db, Notify); Erja = new(Db, Notify, new NoGroups()); Incoming = new(Db, Notify, new FileStore(), new NoNumbering());
        }
        public static int ErjaId(int source) => source * 10 + 2;
        public async Task SeedAsync(bool legacy = true)
        {
            await Db.Database.EnsureCreatedAsync();
            for (int id = 1; id <= 10; id++) Db.Users.Add(new() { Id = id, Username = "user" + id, FirstName = "کاربر", LastName = id.ToString(), IsActive = true, Role = id == 5 ? "Admin" : "Operator" });
            Db.Amalgars.Add(new() { AmalgarId = 1, Title = "جهت اقدام" });
            foreach (var type in new[] { 1, 2, 3 })
            foreach (var n in new[] { 1, 2 })
            {
                var id = type * 100 + n;
                Db.LetterSources.Add(new() { Id = id, SourceType = type });
                if (type == 1) Db.InnerLetters.Add(new() { Id = id, CreatorUserId = 1, Title = "بررسی پیشنهاد همکاری", Text = "BODY-MUST-NOT-BE-FETCHED" });
                if (type == 2) { Db.OutgoingLetters.Add(new() { Id = id, CreatorUserId = 1, Title = "ارسال گزارش ماهانه", Text = "BODY-MUST-NOT-BE-FETCHED" }); Db.OutgoingLetterSigners.Add(new() { SourceId = id, UserId = 7 }); }
                if (type == 3) Db.IncomingLetters.Add(new() { Id = id, CreateUserId = 1, Title = "درخواست اطلاعات تکمیلی", Description = "BODY-MUST-NOT-BE-FETCHED" });
                Db.Erjas.AddRange(
                    new() { ErjaId = id * 10 + 1, SourceId = id, SenderUserId = 1, ReciverUserId = 2, Date = new(2025, 1, 1) },
                    new() { ErjaId = ErjaId(id), SourceId = id, SenderUserId = 2, ReciverUserId = 3, ParentErjaId = id * 10 + 1, Date = new(2025, 1, 2), Answer = legacy ? "پاسخ خصوصی پیشین " + id : "", DateAnswer = n == 1 ? new(2025, 2, 3, 12, 13, 14) : null, TypeTaeed = 1 },
                    new() { ErjaId = id * 10 + 3, SourceId = id, SenderUserId = 1, ReciverUserId = 4, Date = new(2025, 1, 3) },
                    new() { ErjaId = id * 10 + 4, SourceId = id, SenderUserId = 10, ReciverUserId = 3, Date = new(2025, 1, 4) },
                    new() { ErjaId = id * 10 + 5, SourceId = id, SenderUserId = 2, ReciverUserId = 9, Date = new(2025, 1, 5) });
            }
            Db.Roles.Add(new() { Id = 1, Name = "Reader" });
            Db.Roles.Add(new() { Id = 2, Name = "Secretariat" });
            Db.Roles.Add(new() { Id = 3, Name = "InnerOnly" });
            var permission = 1;
            foreach (var module in new[] { "InnerLetters", "OutgoingLetters", "IncomingLetters" })
            {
                Db.Permissions.Add(new() { Id = permission, Module = module, Action = "Read" });
                Db.RolePermissions.Add(new() { RoleId = 1, PermissionId = permission });
                if (module == "InnerLetters") Db.RolePermissions.Add(new() { RoleId = 3, PermissionId = permission });
                permission++;
            }
            Db.Permissions.Add(new() { Id = 4, Module = "OutgoingLetters", Action = "Dabirkhane" });
            Db.RolePermissions.Add(new() { RoleId = 2, PermissionId = 4 });
            foreach (int uid in new[] { 1, 2, 3, 4, 6, 7, 10 }) Db.UserRoles.Add(new() { UserId = uid, RoleId = 1 });
            Db.UserRoles.Add(new() { UserId = 8, RoleId = 2 });
            Db.UserRoles.Add(new() { UserId = 9, RoleId = 3 });
            await Db.SaveChangesAsync(); Db.ChangeTracker.Clear(); Sql.Commands.Clear();
        }
        public LetterRepliesController Controller(int userId, string role = "Operator") => new(Db, Service)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[]
            { new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(ClaimTypes.Name, "fixture"), new Claim(ClaimTypes.Role, role) }, "fixture")) } }
        };
        public async ValueTask DisposeAsync() { await Db.DisposeAsync(); await Connection.DisposeAsync(); }
    }
}
