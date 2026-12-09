namespace Inventory.Client.Pages.Orders;

/// <summary>
/// Detects a single character input edit between a formatted value and the browser's
/// next input value. This lets live formatters recognize their own thousands separators
/// when a digit is inserted or deleted without treating a pasted malformed value as a
/// partially edited grouped number.
/// </summary>
internal static class ShopInputEdit
{
    public static bool IsSingleCharacterEdit(string? previous, string? current)
    {
        previous ??= "";
        current ??= "";
        var commonLength = Math.Min(previous.Length, current.Length);
        var prefix = 0;
        while (prefix < commonLength && previous[prefix] == current[prefix]) prefix++;

        if (prefix == previous.Length && prefix == current.Length) return false;

        if (previous.Length == current.Length)
        {
            return string.CompareOrdinal(previous, prefix + 1, current, prefix + 1,
                previous.Length - prefix - 1) == 0;
        }

        if (previous.Length - current.Length == 1)
        {
            return string.CompareOrdinal(previous, prefix + 1, current, prefix,
                current.Length - prefix) == 0;
        }

        if (current.Length - previous.Length == 1)
        {
            return string.CompareOrdinal(previous, prefix, current, prefix + 1,
                previous.Length - prefix) == 0;
        }

        return false;
    }
}
