using Microsoft.AspNetCore.Components;
namespace Inventory.Client.Pages;
public interface IAuthState { bool IsAdmin { get; } bool Has(string value); }
public static class Fa { public static string Digits<T>(T value) => value?.ToString() ?? ""; }
public interface IToastService { void Error(string s); void Success(string s); void Warning(string s); }
public class HrmShamsiDateInput : ComponentBase {
 [Parameter] public string? Value { get; set; }
 [Parameter] public EventCallback<string> ValueChanged { get; set; }
}

// Unchanged nested panes are test doubles. The affected parent Razor files above
// are compiled verbatim; this is not a full client build or browser test.
public class HrmPersonAvatar : ComponentBase
{
 [Parameter] public int PersonId { get; set; }
 [Parameter] public string? Name { get; set; }
 [Parameter] public bool Large { get; set; }
}
public abstract class CanWritePane : ComponentBase { [Parameter] public bool CanWrite { get; set; } }
public class PersonnelDecreesTab : CanWritePane { }
public class PersonnelCertificatesTab : CanWritePane { }
public class PersonnelComplianceTab : CanWritePane { }
public class PersonnelCompletenessTab : ComponentBase { }
public class PersonnelDossierExtrasPanel : CanWritePane
{
 [Parameter] public int PersonId { get; set; }
 [Parameter] public EventCallback OnDocumentUploaded { get; set; }
}
public class AttendanceDevicesTab : CanWritePane
{
 [Parameter] public int Year { get; set; }
 [Parameter] public int Month { get; set; }
 [Parameter] public EventCallback OnSynced { get; set; }
}
public class AttendanceGeofenceTab : ComponentBase { [Parameter] public EventCallback OnChanged { get; set; } }
