using System.Reflection;
using System.Text.Json;
using Inventory.Api.Data;
using Inventory.Api.Services.Ai;
using Microsoft.EntityFrameworkCore;

namespace LetterReplyTests;

public static class AiPrivacyChecks
{
    public static async Task Run(Action<bool, string> check, string artifacts)
    {
        await using var h = new Harness(); await h.SeedAsync();
        const string secret = "PRIVATE-ANSWER-NOT-FOR-MANAGERS";
        const string publicText = "PUBLIC-ANSWER-FOR-LETTER-VIEWERS";
        var privateRow = await h.Db.Erjas.SingleAsync(e => e.ErjaId == 1012);
        privateRow.Answer = secret; privateRow.ShowForAll = false;
        var publicRow = await h.Db.Erjas.SingleAsync(e => e.ErjaId == 1013);
        publicRow.Answer = publicText; publicRow.ShowForAll = true;
        await h.Db.SaveChangesAsync(); h.Db.ChangeTracker.Clear();
        var explorer = new AiDataExplorer(h.Db);
        static AiExploreRequest Base() => new()
        {
            Entity = "referral", Select = new() { "ErjaId", "Answer" },
            Filters = new() { new() { Field = "SourceId", Op = "eq", Value = "101" } }
        };
        async Task<AiExploreResult> Query(int user, AiExploreRequest request)
        {
            var outcome = await explorer.QueryAsync(user, request, CancellationToken.None);
            if (!outcome.Ok || outcome.Result is null) throw new InvalidOperationException("AI fixture query failed: " + outcome.Error);
            return outcome.Result;
        }
        static string Answer(AiExploreResult result, int id) => (string)result.Rows.Single(r => (int)r[0]! == id)[1]!;
        foreach (var user in new[] { 5, 6 })
        {
            var result = await Query(user, Base());
            check(result.TotalCount == 5 && Answer(result, 1012) == "" && Answer(result, 1013) == publicText,
                $"AI user {user} with ViewAll retains referral metadata and public answers, not another pair's private answer");
            check(!JsonSerializer.Serialize(result).Contains(secret), $"AI user {user} receives no private answer before tool/export serialization");
            foreach (var op in new[] { "eq", "contains", "starts", "in" })
            {
                var request = Base(); request.Filters.Add(new() { Field = "Answer", Op = op, Value = secret });
                var filtered = await Query(user, request);
                check(filtered.TotalCount == 0 && filtered.Rows.Count == 0, $"AI user {user}: Answer/{op} filters and counts cannot probe hidden private text");
            }
            var negative = Base(); negative.Filters.Add(new() { Field = "Answer", Op = "neq", Value = secret });
            check((await Query(user, negative)).TotalCount == 5, $"AI user {user}: negative filters operate on blanked values, not secrets");
            var group = Base(); group.GroupBy = "Answer";
            var grouped = await Query(user, group);
            check(grouped.Rows.Count == 2 && grouped.Rows.Any(r => (string?)r[0] == "" && Convert.ToDecimal(r[1]) == 4m)
                && !JsonSerializer.Serialize(grouped).Contains(secret), $"AI user {user}: group keys and aggregates exclude hidden reply content");
            var order = Base(); order.OrderBy = "Answer"; order.Desc = false;
            var before = await Query(user, order);
            await h.Db.Erjas.Where(e => e.ErjaId == 1012).ExecuteUpdateAsync(s => s.SetProperty(e => e.Answer, "ZZZ-CHANGED-SECRET"));
            var after = await Query(user, order);
            check(JsonSerializer.Serialize(before) == JsonSerializer.Serialize(after), $"AI user {user}: sorting/result order does not depend on hidden answer content");
            await h.Db.Erjas.Where(e => e.ErjaId == 1012).ExecuteUpdateAsync(s => s.SetProperty(e => e.Answer, secret));
        }
        foreach (var user in new[] { 2, 3 })
        {
            var result = await Query(user, Base());
            check(Answer(result, 1012) == secret, $"AI direct party {user} retains legitimate private-answer access");
            var search = Base(); search.Filters.Add(new() { Field = "Answer", Op = "eq", Value = secret });
            check((await Query(user, search)).TotalCount == 1, $"AI direct party {user} can filter their own private answer");
        }
        check(!(await Query(1, Base())).Rows.Any(r => (int)r[0]! == 1012), "AI original author without ViewAll still has the original referral-row scope");
        var denied = await explorer.QueryAsync(10, Base(), CancellationToken.None);
        check(!denied.Ok && denied.Result is null, "AI redaction does not bypass the existing module gate");
        var allFields = Base(); allFields.Select = null;
        var all = await Query(6, allFields);
        var catalog = AiDataCatalog.Find("referral")!;
        check(all.Columns.Select(c => c.Key).SequenceEqual(catalog.Fields.Select(f => f.Name)) && all.Rows.Count == 5,
            "AI referral projection preserves every existing catalog field rather than removing ViewAll referral rows");
        var read = typeof(AiDataExplorer).GetMethod("ReadQuery", BindingFlags.NonPublic | BindingFlags.Instance)!.MakeGenericMethod(typeof(Erja));
        var projected = (IQueryable<Erja>)read.Invoke(explorer, new object[] { 6 })!;
        var masked = await projected.SingleAsync(e => e.ErjaId == 1012);
        check(masked.Answer == "" && masked.TypeTaeed == 0 && masked.DateAnswer == null && masked.Source == null && masked.UserReciver == null,
            "AI read query materializes no private reply metadata or raw entity navigation");
        check(await h.Db.Erjas.Where(e => e.ErjaId == 1012).Select(e => e.Answer).SingleAsync() == secret && !h.Db.ChangeTracker.HasChanges(),
            "AI redaction is read-only and never erases stored private answers");
        using var sqlDb = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer("Server=invalid;Database=fixture;User Id=fixture;Password=fixture;TrustServerCertificate=True").Options);
        var sqlExplorer = new AiDataExplorer(sqlDb);
        var sqlQuery = (IQueryable<Erja>)read.Invoke(sqlExplorer, new object[] { 6 })!;
        var sql = sqlQuery.Where(e => e.Answer.Contains(secret)).OrderBy(e => e.Answer).Take(10).ToQueryString();
        check(sql.Contains("CASE") && sql.Contains("ShowForAll") && sql.Contains("SenderUserId") && sql.Contains("ReciverUserId")
            && sql.Contains("WHERE") && sql.Contains("ORDER BY"), "AI SQL Server translates privacy projection through filters and ordering without connecting");
        await File.WriteAllTextAsync(Path.Combine(artifacts, "ai-referral-sqlserver-translation.sql"), sql);
        await File.WriteAllTextAsync(Path.Combine(artifacts, "ai-referral-privacy-sqlite.sql"), string.Join("\n\n", h.Sql.Commands.Where(c => c.Contains("CASE"))));
    }
}
