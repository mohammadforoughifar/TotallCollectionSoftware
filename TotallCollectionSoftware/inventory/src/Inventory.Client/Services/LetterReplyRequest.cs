namespace Inventory.Client.Services;

/// <summary>One key per logical submission; retries of unchanged content reuse it.</summary>
public sealed class LetterReplyRequest
{
    private (string Kind, int SourceId, long TargetId, string Text, bool Public, int Action)? payload;
    private Guid key;

    public Guid For(string kind, int sourceId, long targetId, string text, bool showForAll, int action = 0)
    {
        var next = (kind, sourceId, targetId, text.Trim(), showForAll, action);
        if (payload != next || key == Guid.Empty) { payload = next; key = Guid.NewGuid(); }
        return key;
    }

    public void Reset() { payload = null; key = Guid.Empty; }
}
