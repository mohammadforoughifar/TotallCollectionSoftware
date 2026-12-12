using Microsoft.AspNetCore.Components;

namespace Inventory.Client.Shared;

/// <summary>رویداد سفارشیِ بستن پنجره‌ی DatePicker با کلیک بیرون (dispatch از جاوااسکریپت).</summary>
// Razor discovers custom DOM events on a public class named EventHandlers.
// The directive includes "on"; the native event dispatched by JS remains "dpclose".
[EventHandler("ondpclose", typeof(EventArgs), false, false)]
public static class EventHandlers { }
