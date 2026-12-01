using System.Data.Common;
using Inventory.Shared.Dtos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Inventory.Api.Data
{
    // Deliberately restricted relational context, not the production SQL Server schema.
    // The service, queried entities, LINQ projection, DTOs and Razor are real source.
    public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
    {
        public int? ActiveCompanyId => null;
        public DbSet<User> Users => Set<User>();
        public DbSet<OutgoingLetter> OutgoingLetters => Set<OutgoingLetter>();
        public DbSet<OutgoingLetterSigner> OutgoingLetterSigners => Set<OutgoingLetterSigner>();
        public DbSet<OutgoingLetterCopyTo> OutgoingLetterCopyToes => Set<OutgoingLetterCopyTo>();
        public DbSet<OutgoingPishnevisLetter> OutgoingPishnevisLetters => Set<OutgoingPishnevisLetter>();
        public DbSet<LetterSource> LetterSources => Set<LetterSource>();
        public DbSet<Erja> Erjas => Set<Erja>();
        public DbSet<LetterBayegani> LetterBayeganis => Set<LetterBayegani>();
        public DbSet<RelatedLetter> RelatedLetters => Set<RelatedLetter>();
        public DbSet<AppAttachment> AppAttachments => Set<AppAttachment>();
        public DbSet<SystemCompany> SystemCompanies => Set<SystemCompany>();
        public DbSet<Semat> Semats => Set<Semat>();
        public DbSet<Permission> Permissions => throw new InvalidOperationException("Unexpected permissions query");
        public DbSet<RolePermission> RolePermissions => throw new InvalidOperationException("Unexpected role query");
        public DbSet<UserRole> UserRoles => throw new InvalidOperationException("Unexpected user-role query");

        protected override void OnModelCreating(ModelBuilder model)
        {
            model.Ignore<Permission>(); model.Ignore<RolePermission>(); model.Ignore<UserRole>();
            model.Ignore<Organization>(); model.Ignore<ShiftGroup>();
            model.Entity<User>().Ignore(user => user.ShiftGroup);
            model.Entity<User>().Property(user => user.Id).ValueGeneratedNever();
            model.Entity<OutgoingLetter>().HasOne(letter => letter.Source).WithOne(source => source.OutgoingLetter)
                .HasForeignKey<OutgoingLetter>(letter => letter.Id);
            model.Entity<OutgoingLetter>().HasOne(letter => letter.Creator).WithMany().HasForeignKey(letter => letter.CreatorUserId);
            model.Entity<OutgoingLetter>().Ignore(letter => letter.Signers);
            model.Entity<OutgoingLetterSigner>().HasOne(signer => signer.Source).WithMany(source => source.OutgoingSigners)
                .HasForeignKey(signer => signer.SourceId);
            model.Entity<OutgoingLetterSigner>().HasOne(signer => signer.User).WithMany().HasForeignKey(signer => signer.UserId);
            // Detail projection traverses related-source navigation even for an empty
            // related list. Keep these relationships rather than copying that query.
            model.Entity<InnerLetter>().HasOne(letter => letter.Source).WithOne(source => source.InnerLetter)
                .HasForeignKey<InnerLetter>(letter => letter.Id);
            model.Entity<InnerLetter>().HasOne(letter => letter.Creator).WithMany().HasForeignKey(letter => letter.CreatorUserId);
            model.Entity<LetterSource>().HasOne(source => source.IncomingLetter).WithOne()
                .HasForeignKey<IncomingLetter>(letter => letter.Id);
            model.Entity<RelatedLetter>().HasOne(related => related.Letter).WithMany(source => source.RelatedLetters).HasForeignKey(related => related.LetterId);
            model.Entity<RelatedLetter>().HasOne(related => related.RelateLetter).WithMany(source => source.RelatedToLetters).HasForeignKey(related => related.RelateLetterId);
            model.Entity<Erja>().HasKey(erja => erja.ErjaId);
            model.Entity<Erja>().HasOne(erja => erja.Source).WithMany(source => source.Erjas).HasForeignKey(erja => erja.SourceId);
            model.Entity<Erja>().HasOne(erja => erja.UserReciver).WithMany().HasForeignKey(erja => erja.ReciverUserId);
            model.Entity<Erja>().HasOne(erja => erja.UserSender).WithMany().HasForeignKey(erja => erja.SenderUserId);
            model.Entity<Erja>().Ignore(erja => erja.Amalgar);
            model.Ignore<Amalgar>();
            model.Entity<LetterBayegani>().HasKey(folder => folder.BayeganiId);
            model.Entity<OutgoingPishnevisLetter>().HasKey(draft => draft.PishnevisId);
            model.Entity<OutgoingPishnevisLetter>().Ignore(draft => draft.User);
            model.Entity<Semat>().HasKey(position => position.SematId);
            model.Entity<Semat>().Ignore(position => position.Organization).Ignore(position => position.User);
        }
    }

    // Unrelated module shapes only; never queried by these focused tests.
    public sealed class ShiftGroup { }
    public sealed class Organization { }
    public sealed class IncomingLetter { public int Id { get; set; } public string? LetterNumber { get; set; } public string Title { get; set; } = ""; }
    public sealed class Permission { public int Id { get; set; } public string Module { get; set; } = ""; public string Action { get; set; } = ""; }
    public sealed class RolePermission { public int PermissionId { get; set; } public int RoleId { get; set; } }
    public sealed class UserRole { public int UserId { get; set; } public int RoleId { get; set; } }
}
namespace Inventory.Api.Hubs { internal sealed class UnusedHubNamespace { } }
namespace Inventory.Api.Services.Core
{
    public static class TehranClock { public static DateTime Now() => new(2026, 11, 21); }
}
namespace Inventory.Api.Services
{
    public interface INotifyService
    {
        Task SendAsync(int id, string title, string body, string sender, string category, string link);
        Task SendManyAsync(IEnumerable<int> ids, string title, string body, string sender, string category, string link);
        Task BroadcastChangedAsync(string scope);
    }
    public interface ILetterGroupService
    {
        Task<bool> CheckGroupIdsAsync(IEnumerable<int> ids);
        Task<List<int>> ExpandToUserIdsAsync(IEnumerable<int> ids);
    }
    public interface ILetterStratureService
    {
        Task<string?> TotalNumberAsync(int number, int typeForm, DateTime? date = null, int? sematId = null, int? userId = null);
    }
    public interface IEmailService { }
}
namespace Inventory.Api.Services.Office.Email { internal sealed class UnusedEmailNamespace { } }
namespace Inventory.Api.Services.Office.Outgoing
{
    public partial class OutgoingLetterService
    {
        public Task<DabirkhaneRegisterResultDto> DabirkhaneRegisterAsync(int letterId, DabirkhaneRegisterDto dto, int userId, string userName)
            => throw new InvalidOperationException("Email/secretariat writes are outside this read-only test");
    }
}
namespace OutgoingSentRecipientTests
{
    public sealed class SqlRecorder : DbCommandInterceptor
    {
        public List<string> Commands { get; } = new();
        public List<Dictionary<string, string>> Parameters { get; } = new();
        public void Clear() { Commands.Clear(); Parameters.Clear(); }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            Parameters.Add(command.Parameters.Cast<DbParameter>().ToDictionary(value => value.ParameterName, value => value.Value?.ToString() ?? ""));
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
