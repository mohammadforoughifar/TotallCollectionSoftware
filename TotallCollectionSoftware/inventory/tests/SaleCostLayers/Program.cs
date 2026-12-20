using Inventory.Shared;

// سناریوی واقعی گزارش‌شده: ۹۱ عدد ۷۹۰٬۰۰۰ ریالی، ۹ عدد ۹۰۰٬۰۰۰ ریالی و ۱۹٬۰۰۰ عدد
// ۱٬۰۰۰٬۰۰۰ ریالی؛ فروش ۲۰۰ عدد به ۱٬۲۰۰٬۰۰۰ ریال.
// هدف: بهای تمام‌شدهٔ پیش‌نمایش فرم و سند ثبت‌شده یکی باشد و از روش تنظیمات پیروی کند.

static void Check(bool ok, string message)
{
    if (!ok) throw new Exception("FAIL: " + message);
    Console.WriteLine("PASS: " + message);
}

static void Exact(decimal actual, decimal expected, string message)
    => Check(actual == expected, $"{message} (expected {expected}, got {actual})");

static void Near(decimal actual, decimal expected, string message)
    => Check(Math.Abs(actual - expected) < 0.01m, $"{message} (expected {expected}, got {actual})");

var moves = new List<SaleCostMove>
{
    new(1, TransactionType.Purchase, 91m, 790_000m),
    new(2, TransactionType.Purchase, 9m, 900_000m),
    new(3, TransactionType.Purchase, 19_000m, 1_000_000m)
};
const decimal defaultCost = 0m;
const decimal salePrice = 1_200_000m;
const decimal revenue = 200m * salePrice;

// ---------- FIFO ----------
var fifo = SaleCostLayers.Compute(moves, new[] { 10 }, SaleCostLayers.Fifo, defaultCost)[10];
Near(fifo.UnitCost, 899_950m, "FIFO consumes the oldest layers first: (91×790,000 + 9×900,000 + 100×1,000,000) / 200");
Check(!fifo.IsEstimated, "FIFO with enough stock is a firm cost");
Exact(200m * fifo.UnitCost, 179_990_000m, "FIFO cost of 200 units matches the hand calculation");
Exact(revenue - 200m * fifo.UnitCost, 60_010_000m, "FIFO line profit matches the hand calculation");

// ---------- LIFO ----------
var lifo = SaleCostLayers.Compute(moves, new[] { 10 }, SaleCostLayers.Lifo, defaultCost)[10];
Near(lifo.UnitCost, 1_000_000m, "LIFO consumes the newest layer first");
Exact(200m * lifo.UnitCost, 200_000_000m, "LIFO cost of 200 units");
Exact(revenue - 200m * lifo.UnitCost, 40_000_000m, "LIFO line profit");

// ---------- Average ----------
var average = SaleCostLayers.Compute(moves, new[] { 10 }, SaleCostLayers.Average, defaultCost)[10];
Near(average.UnitCost, 19_079_990_000m / 19_100m, "average cost is the weighted average of the purchases");
Near(average.UnitCost, 998_952.3560209424m, "average unit cost is 998,952.356 ریال");
Near(revenue - 200m * average.UnitCost, 40_209_528.80m, "average profit reproduces the number the form used to show (40,209,529 rounded)");

// ---------- LIFO spill-over into the previous layer ----------
var spill = new List<SaleCostMove>
{
    new(1, TransactionType.Purchase, 19_000m, 1_000_000m),
    new(2, TransactionType.Purchase, 91m, 800_000m)
};
var spillCost = SaleCostLayers.Compute(spill, new[] { 9 }, SaleCostLayers.Lifo, defaultCost)[9];
Near(spillCost.UnitCost, (91m * 800_000m + 18_959m * 1_000_000m) / 19_050m, "LIFO spills into the next layer");

// ---------- two rows of the same invoice consume in order ----------
var twoRows = SaleCostLayers.Compute(moves, new[] { 10, 11 }, SaleCostLayers.Fifo, defaultCost);
Near(twoRows[10].UnitCost, 899_950m, "first row of the invoice takes the oldest layers");
Near(twoRows[11].UnitCost, 1_000_000m, "second row of the same invoice continues from the remaining layers");

// ---------- a sale return is restored at its recorded cost ----------
var withReturn = new List<SaleCostMove>(moves)
{
    new(20, TransactionType.SaleReturn, 50m, salePrice, 1_000_000m)
};
var afterReturn = SaleCostLayers.Compute(withReturn, new[] { 30 }, SaleCostLayers.Lifo, defaultCost)[30];
Near(afterReturn.UnitCost, 1_000_000m, "a sale return is restored at its recorded cost, not at the sale price");
Check(!afterReturn.IsEstimated, "a recorded return keeps the history firm");

// ---------- missing recorded cost marks the estimate, never a false firm number ----------
var unknownReturn = new List<SaleCostMove>(moves)
{
    new(21, TransactionType.SaleReturn, 5m, salePrice, null)
};
var afterUnknownReturn = SaleCostLayers.Compute(unknownReturn, new[] { 40 }, SaleCostLayers.Fifo, defaultCost)[40];
Check(afterUnknownReturn.IsEstimated, "a sale return without a recorded cost makes later costs estimated");
Near(afterUnknownReturn.UnitCost, 899_950m, "the estimated cost still uses the real purchase layers");

// ---------- a line that never appears gets no cost entry ----------
Check(!SaleCostLayers.Compute(moves, new[] { 70 }, SaleCostLayers.Fifo, 500_000m).ContainsKey(70),
    "a line that never appears gets no cost entry");


var bigSale = new List<SaleCostMove>
{
    new(1, TransactionType.Purchase, 10m, 100_000m),
    new(2, TransactionType.Sale, 15m, 0m)
};
var oversold = SaleCostLayers.Compute(bigSale, new[] { 2 }, SaleCostLayers.Lifo, defaultCost)[2];
Check(oversold.IsEstimated, "a sale beyond available layers is flagged as estimated");
Near(oversold.UnitCost, 100_000m, "the shortfall is valued at the last known layer cost");

// ---------- opening/adjustment resets the layers ----------
var withOpening = new List<SaleCostMove>
{
    new(1, TransactionType.Purchase, 10m, 100m),
    new(2, TransactionType.Initial, 5m, 300m),
    new(3, TransactionType.Sale, 3m, 0m)
};
var opening = SaleCostLayers.Compute(withOpening, new[] { 3 }, SaleCostLayers.Fifo, defaultCost)[3];
Near(opening.UnitCost, 300m, "an opening balance starts a new cost basis");

// ---------- non-stock returns never touch the layers ----------
var nonStock = new List<SaleCostMove>
{
    new(1, TransactionType.Purchase, 10m, 100m),
    new(2, TransactionType.SaleReturn, 4m, 0m, 0m, NonStockReturn: true),
    new(3, TransactionType.Sale, 10m, 0m)
};
var nonStockCost = SaleCostLayers.Compute(nonStock, new[] { 3 }, SaleCostLayers.Fifo, defaultCost)[3];
Near(nonStockCost.UnitCost, 100m, "a return that does not re-enter stock leaves the layers untouched");
Check(!nonStockCost.IsEstimated, "non-stock returns do not make the cost estimated");

// ---------- method normalisation ----------
Check(SaleCostLayers.NormalizeMethod(null) == SaleCostLayers.Average, "missing method means average");
Check(SaleCostLayers.NormalizeMethod(" lifo ") == SaleCostLayers.Lifo, "method is normalised");
Check(SaleCostLayers.MethodTitle("FIFO").Contains("FIFO"), "method title is shown to the user");

// Net scrap is based on movement dates, retaining historical cost and unknown values.
var scrapReport = ScrapReportProjection.Build(new[] {
    new ScrapReportMovement(1, "انبار", 1, "کالا", "عدد", "خرابی", false, 4m, 100_000m),
    new ScrapReportMovement(1, "انبار", 1, "کالا", "عدد", "خرابی", true, 1m, 100_000m)
}, null, null);
Check(scrapReport.Rows.Single().NetQuantity == 3m && scrapReport.NetValue == 300_000m &&
      scrapReport.ScrapValue == 400_000m && scrapReport.ReturnValue == 100_000m,
    "scrap report reconciles four units, one return and 300000 net");
var onlyReturn = ScrapReportProjection.Build(new[] {
    new ScrapReportMovement(1, "انبار", 1, "کالا", "عدد", "خرابی", true, 1m, 100_000m)
}, null, null);
Check(onlyReturn.Rows.Single().NetQuantity == -1m && onlyReturn.NetValue == -100_000m,
    "a return in a later period is negative without pulling its out-of-period source");
var unknownCost = ScrapReportProjection.Build(new[] {
    new ScrapReportMovement(1, "انبار", 1, "کالا", "عدد", "خرابی", false, 1m, null)
}, null, null);
Check(unknownCost.MissingCostLines == 1 && unknownCost.NetValue is null && unknownCost.Rows.Single().NetValue is null,
    "missing historical cost remains unknown instead of being treated as zero");

Console.WriteLine("ALL SALE-COST LAYER CHECKS PASSED");
