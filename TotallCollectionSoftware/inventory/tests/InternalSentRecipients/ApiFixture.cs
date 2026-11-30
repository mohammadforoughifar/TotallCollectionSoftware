using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Inventory.Api.Data
{
    public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
    {
        public DbSet<User> Users => Set<User>();
        public DbSet<InnerLetter> InnerLetters => Set<InnerLetter>();
        public DbSet<LetterSource> LetterSources => Set<LetterSource>();
        public DbSet<Erja> Erjas => Set<Erja>();
        public DbSet<LetterBayegani> LetterBayeganis => Set<LetterBayegani>();
        public DbSet<PishnevisLetter> PishnevisLetters => Set<PishnevisLetter>();
        public DbSet<RelatedLetter> RelatedLetters => Set<RelatedLetter>();
        public DbSet<AppAttachment> AppAttachments => Set<AppAttachment>();
        protected override void OnModelCreating(ModelBuilder model)
        {
            model.Entity<User>().Ignore(user => user.ShiftGroup);
            model.Entity<InnerLetter>().HasOne(letter => letter.Source).WithOne(source => source.InnerLetter)
                .HasForeignKey<InnerLetter>(letter => letter.Id);
            model.Entity<InnerLetter>().HasOne(letter => letter.Creator).WithMany().HasForeignKey(letter => letter.CreatorUserId);
            model.Entity<LetterSource>().Ignore(source => source.OutgoingLetter).Ignore(source => source.IncomingLetter)
                .Ignore(source => source.OutgoingSigners).Ignore(source => source.RelatedLetters).Ignore(source => source.RelatedToLetters);
            model.Entity<Erja>().HasKey(erja => erja.ErjaId);
            model.Entity<Erja>().HasOne(erja => erja.Source).WithMany(source => source.Erjas).HasForeignKey(erja => erja.SourceId);
            model.Entity<Erja>().HasOne(erja => erja.UserReciver).WithMany().HasForeignKey(erja => erja.ReciverUserId);
            model.Entity<Erja>().HasOne(erja => erja.UserSender).WithMany().HasForeignKey(erja => erja.SenderUserId);
            model.Entity<Erja>().Ignore(erja => erja.Amalgar);
            model.Ignore<Amalgar>();
            model.Entity<LetterBayegani>().HasKey(folder => folder.BayeganiId);
            model.Entity<PishnevisLetter>().HasKey(draft => draft.PishnevisId);
            model.Entity<PishnevisLetter>().Ignore(draft => draft.User);
            model.Entity<RelatedLetter>().Ignore(related => related.Letter).Ignore(related => related.RelateLetter);
        }
    }
    // Referenced by production entities/non-list methods but not part of this test database.
    public sealed class ShiftGroup { }
    public sealed class OutgoingLetter { public string? LetterNumber { get; set; } public string Title { get; set; } = ""; }
    public sealed class IncomingLetter { public string? LetterNumber { get; set; } public string? NumberLetterVarede { get; set; } public int NumberSabt { get; set; } public string Title { get; set; } = ""; }
    public sealed class OutgoingLetterSigner { }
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
        Task<string?> TotalNumberAsync(int number, int typeForm, DateTime? date = null, int? userId = null);
    }
    public sealed class FileStore
    {
        public string? Move(string path, string module, int id) => throw new InvalidOperationException("Unexpected file mutation");
    }
}
namespace SentRecipientTests
{
    public sealed class SqlRecorder : DbCommandInterceptor
    {
        public List<string> Commands { get; } = new();
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
