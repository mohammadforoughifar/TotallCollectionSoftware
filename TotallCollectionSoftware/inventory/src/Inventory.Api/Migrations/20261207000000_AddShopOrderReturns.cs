using Inventory.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Inventory.Api.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261207000000_AddShopOrderReturns")]
public partial class AddShopOrderReturns : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (ActiveProvider != "Microsoft.EntityFrameworkCore.Sqlite") { migrationBuilder.Sql(ShopOrderReturnSchemaV1.SqlServer); return; }
        migrationBuilder.Sql(@"ALTER TABLE Transactions ADD COLUMN ReturnOfOrderId INTEGER REFERENCES Transactions(Id);
ALTER TABLE Transactions ADD COLUMN ReturnOperationId TEXT;
ALTER TABLE Transactions ADD COLUMN ReturnBalanceAfter TEXT;
ALTER TABLE Transactions ADD COLUMN ReturnedBy TEXT;
ALTER TABLE TransactionLines ADD COLUMN ReturnOfLineId INTEGER REFERENCES TransactionLines(Id);
ALTER TABLE TransactionLines ADD COLUMN StockBeforeReturn TEXT;
ALTER TABLE TransactionLines ADD COLUMN NonStockReturn INTEGER NOT NULL DEFAULT 0;");
        migrationBuilder.Sql(ShopOrderReturnSchemaV1.SqliteIndexes);
    }
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Shop return history must be retained.");
}
