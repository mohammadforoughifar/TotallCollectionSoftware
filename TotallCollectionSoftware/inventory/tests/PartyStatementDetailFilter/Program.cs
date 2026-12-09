using System.Reflection;
using Inventory.Client.Pages.Operations;
using Inventory.Client.Services;
using Inventory.Shared;
using Inventory.Shared.Dtos;

var page = new PartyStatementsReport();
var type = page.GetType();
const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
void SetField(string name, object? value) => type.GetField(name, flags)!.SetValue(page, value);
T Field<T>(string name) => (T)type.GetField(name, flags)!.GetValue(page)!;
void SetService(string name, object service) => type.GetProperty(name, flags)!.SetValue(page, service);
Task Call(string name, params object[] args) => (Task)type.GetMethod(name, flags)!.Invoke(page, args)!;
void Action(string name) => type.GetMethod(name, flags)!.Invoke(page, null);
void Check(bool ok, string label) { if (!ok) throw new Exception(label); Console.WriteLine("PASS: " + label); }
var calls = new List<(int Id, DateTime? From, DateTime? To)>();
TaskCompletionSource<PartyStatementDetailDto>? held = null;
var fail = false;
var service = ServiceProxy.Create<IPartyService>((m, a) =>
{
    if (m.Name != nameof(IPartyService.GetPartyStatementDetailAsync)) throw new NotSupportedException(m.Name);
    calls.Add(((int)a[0]!, (DateTime?)a[1], (DateTime?)a[2]));
    if (fail) return Task.FromException<PartyStatementDetailDto>(new Exception("offline"));
    if (held is not null) return held.Task;
    return Task.FromResult(new PartyStatementDetailDto { PartyId = (int)a[0]!, PartyName = "test", ClosingBalance = calls.Count });
});
var toast = new ToastService();
SetService("PartySvc", service);
SetService("Toast", toast);
var first = new DateTime(2026, 1, 1); var last = new DateTime(2026, 1, 31);
SetField("fromDate", first); SetField("toDate", last);
await Call("ViewPartyDetail", 9);
Check(calls.Single() == (9, first, last) && Field<DateTime?>("detailFrom") == first && Field<DateTime?>("detailTo") == last, "detail starts with the summary's applied dates");
var from = first.AddDays(2); var to = first.AddDays(5);
SetField("detailFrom", from); SetField("detailTo", to);
Check(calls.Count == 1, "draft dates do not query until applied");
await Call("ApplyDetailFilter");
Check(calls.Last() == (9, from, to) && Field<PartyStatementDetailDto>("selectedPartyDetail").ClosingBalance == 2, "apply reloads the selected statement");
SetField("detailFrom", last); SetField("detailTo", first);
await Call("ApplyDetailFilter");
Check(calls.Count == 2 && toast.Toasts.Any(t => t.Message == DateRangeFilter.InvalidMessage), "invalid range is rejected without a request");
await Call("ClearDetailFilter");
Check(calls.Last() == (9, null, null) && Field<DateTime?>("detailFrom") is null && Field<DateTime?>("detailTo") is null, "clear reloads the complete history");
SetField("detailFrom", first); fail = true;
await Call("ApplyDetailFilter"); fail = false;
Check(Field<DateTime?>("detailFrom") is null && Field<PartyStatementDetailDto>("selectedPartyDetail").ClosingBalance == 3, "failed reload preserves the applied statement and restores the filter");
SetField("detailFrom", from);
held = new(); var pending = Call("ApplyDetailFilter");
Action("BackToList"); held.SetResult(new PartyStatementDetailDto { PartyId = 9, PartyName = "stale" }); await pending;
Check(Field<PartyStatementDetailDto?>("selectedPartyDetail") is null, "late response cannot reopen a closed statement");

public class ServiceProxy : DispatchProxy
{
    private Func<MethodInfo, object?[], object?> _handler = default!;
    public static T Create<T>(Func<MethodInfo, object?[], object?> handler) where T : class
    {
        var result = DispatchProxy.Create<T, ServiceProxy>();
        ((ServiceProxy)(object)result)._handler = handler;
        return result;
    }
    protected override object? Invoke(MethodInfo? method, object?[]? args) => _handler(method!, args!);
}
