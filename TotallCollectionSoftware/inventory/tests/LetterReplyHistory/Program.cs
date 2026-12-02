using System.Text.Json;
using LetterReplyTests;

if (args.FirstOrDefault() == "--serve") { await BrowserServer.Run(args.Skip(1).ToArray()); return; }
var artifacts = Path.GetFullPath(args.FirstOrDefault() ?? "artifacts");
Directory.CreateDirectory(artifacts);
var checks = new List<string>();
void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("FAIL: " + message);
    checks.Add(message); Console.WriteLine("PASS " + checks.Count + ": " + message);
}
await BackendChecks.Run(Check, artifacts);
await AiPrivacyChecks.Run(Check, artifacts);
await SqlServerChecks.Run(Check, artifacts);
await UiChecks.Run(Check, artifacts);
await IncomingCallbackChecks.Run(Check);
await File.WriteAllTextAsync(Path.Combine(artifacts, "checks.json"), JsonSerializer.Serialize(new { count = checks.Count, checks }, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"ALL {checks.Count} letter reply history checks passed.");
