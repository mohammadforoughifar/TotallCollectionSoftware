using Inventory.Shared.Security;
using Microsoft.AspNetCore.Components;

namespace Inventory.Client.Services;

/// <summary>
/// One safe HTML result per current letter body, not one sanitization per render.
/// Large embedded images must not be scanned/allocated again on each UI event.
/// The cache belongs to a single reader; it is never shared between users or letters.
/// </summary>
public sealed class SanitizedLetterBody
{
    private readonly bool _deferImages;
    private string? _source;
    private MarkupString _rendered;

    /// <param name="deferImages">Browser-only hints; original data and PDF printing are unchanged.</param>
    public SanitizedLetterBody(bool deferImages = false) => _deferImages = deferImages;

    public MarkupString Get(string? html)
    {
        if (ReferenceEquals(_source, html)) return _rendered;
        // An attachment/read-status refresh may deserialize the identical text into
        // a new string. Compare it once, then remember the new reference as well.
        if (string.Equals(_source, html, StringComparison.Ordinal))
        {
            _source = html;
            return _rendered;
        }

        var safe = RichLetterHtml.Sanitize(html);
        if (_deferImages)
        {
            // Only sanitizer-generated tags are touched: attribute values are encoded
            // and cannot contain a literal '<img '. Never insert unsanitized HTML.
            safe = safe.Replace("<img ", "<img loading=\"lazy\" decoding=\"async\" ", StringComparison.Ordinal);
        }
        // Update only after successful sanitization; an exception must not cache an
        // unprocessed input as if it had already been validated.
        _source = html;
        _rendered = new MarkupString(safe);
        return _rendered;
    }

    public void Reset()
    {
        _source = null;
        _rendered = default;
    }
}
