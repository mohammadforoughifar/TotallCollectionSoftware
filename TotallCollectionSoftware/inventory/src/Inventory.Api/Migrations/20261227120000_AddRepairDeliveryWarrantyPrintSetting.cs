using Inventory.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Inventory.Api.Migrations;

/// <summary>افزودن سوئیچ اختیاری بخش گارانتی به تنظیمات چاپ شرکت.</summary>
[DbContext(typeof(AppDbContext))]
[Migration("20261227120000_AddRepairDeliveryWarrantyPrintSetting")]
public class AddRepairDeliveryWarrantyPrintSetting : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (migrationBuilder.ActiveProvider.Contains("Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            // SQLite با EnsureCreated راه‌اندازی می‌شود و ستونِ تازه توسط
            // ShopPrintSettingsSchemaV1.EnsureAsync به‌صورت شرطی و idempotent اضافه
            // می‌شود؛ اینجا ALTER غیرشرطی صادر نمی‌کنیم.
            return;
        }

        migrationBuilder.Sql(@"
IF OBJECT_ID(N'dbo.ShopPrintSettings', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.ShopPrintSettings', N'RepairDeliveryWarrantyEnabled') IS NULL
    ALTER TABLE [dbo].[ShopPrintSettings] ADD [RepairDeliveryWarrantyEnabled] bit NOT NULL DEFAULT(0);");
    }

    protected override void Down(MigrationBuilder migrationBuilder) { }
}
