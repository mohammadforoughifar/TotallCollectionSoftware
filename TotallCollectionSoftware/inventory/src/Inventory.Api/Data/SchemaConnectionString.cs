using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Inventory.Api.Data;

/// <summary>
/// Read the configured EF options string, never the password-stripped string of an opened
/// SqlConnection. Allows schema helpers to reconnect with Persist Security Info=False.
/// Does not change settings, credentials, authentication, pooling or persistence policy.
/// Never log the return value. Contexts configured with an external connection retain their
/// normal fallback; production UseSqlServer(string) supplies the original options string.
/// </summary>
internal static class SchemaConnectionString
{
    internal static string For(DbContext db)
    {
        var configured = db.GetService<IDbContextOptions>().Extensions
            .OfType<RelationalOptionsExtension>()
            .Select(x => x.ConnectionString)
            .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
        return configured ?? db.Database.GetDbConnection().ConnectionString;
    }
}
