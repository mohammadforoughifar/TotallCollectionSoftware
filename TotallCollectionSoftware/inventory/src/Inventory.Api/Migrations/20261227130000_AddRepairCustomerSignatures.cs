using Inventory.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Inventory.Api.Migrations;

/// <summary>دو امضای مستقل مشتری برای دریافت و تحویل دستگاه تعمیراتی.</summary>
[DbContext(typeof(AppDbContext))]
[Migration("20261227130000_AddRepairCustomerSignatures")]
public class AddRepairCustomerSignatures : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (migrationBuilder.ActiveProvider.Contains("Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            // SQLite با EnsureCreated و RepairSignatureSchemaV1 خودتعمیر می‌شود.
            return;
        }
        migrationBuilder.Sql(RepairSignatureSchemaV1.SqlServer);
    }

    protected override void Down(MigrationBuilder migrationBuilder) { }
}
