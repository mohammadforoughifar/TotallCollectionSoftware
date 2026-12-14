using Inventory.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Inventory.Api.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261214110000_AddProformaValiditySetting")]
public class AddProformaValiditySetting : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (migrationBuilder.ActiveProvider.Contains("Sqlite", StringComparison.OrdinalIgnoreCase))
            migrationBuilder.Sql("ALTER TABLE AppSettings ADD COLUMN ProformaValidityDays INTEGER NOT NULL DEFAULT 7;");
        else
            migrationBuilder.Sql("IF COL_LENGTH(N'dbo.AppSettings', N'ProformaValidityDays') IS NULL ALTER TABLE dbo.AppSettings ADD ProformaValidityDays int NOT NULL DEFAULT(7);");
    }
    protected override void Down(MigrationBuilder migrationBuilder) { }
}
