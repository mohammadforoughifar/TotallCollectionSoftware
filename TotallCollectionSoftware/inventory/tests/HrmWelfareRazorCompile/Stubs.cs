using Microsoft.AspNetCore.Components;
namespace Inventory.Client.Pages;
public interface IAuthState { bool IsAdmin { get; } bool Has(string value); }
public static class Fa { public static string Digits<T>(T value) => value?.ToString() ?? ""; }
public interface IToastService { void Error(string s); void Success(string s); void Warning(string s); }
public class HrmShamsiDateInput : ComponentBase {
 [Parameter] public string? Value { get; set; }
 [Parameter] public EventCallback<string> ValueChanged { get; set; }
}
