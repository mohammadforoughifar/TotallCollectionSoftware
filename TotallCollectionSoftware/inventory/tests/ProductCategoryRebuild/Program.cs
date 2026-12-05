using System.Text.Json;
using CategoryRebuildTests;

var live = args.Contains("--sqlserver", StringComparer.Ordinal);
var artifacts = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) ?? "artifacts");
Directory.CreateDirectory(artifacts);
var checks = new List<string>();
void Check(bool condition, string label)
{
    if (!condition) throw new InvalidOperationException("FAIL: " + label);
    checks.Add(label); Console.WriteLine($"PASS {checks.Count}: {label}");
}
await SqliteChecks.Run(Check, artifacts);
await SqlServerChecks.Run(Check, artifacts);
if (live) await LiveSqlServerChecks.Run(Check, artifacts);
await File.WriteAllTextAsync(Path.Combine(artifacts, "checks.json"), JsonSerializer.Serialize(new
{
    count = checks.Count, checks, live_sql_server = live,
    scope = "Real production rebuild helper/entities; restricted relational model. SQL Server transport is simulated unless --sqlserver was explicitly executed. No full API build or production data."
}, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"ALL {checks.Count} PRODUCT CATEGORY REBUILD CHECKS PASSED. Live SQL Server: {live}.");
