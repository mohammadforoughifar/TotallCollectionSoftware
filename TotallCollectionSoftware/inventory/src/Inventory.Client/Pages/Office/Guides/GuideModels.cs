namespace Inventory.Client.Pages.Office.Guides;

public enum GuideSceneKind
{
    Form,
    LetterDocument,
    Workflow,
    Inbox,
    Account,
    RouteMap
}

public sealed record GuideVisualField(string Label, string Value);

/// <summary>A clearly-labeled educational illustration, not a captured application screen.</summary>
public sealed record GuideScene(
    GuideSceneKind Kind,
    string Caption,
    string Heading,
    IReadOnlyList<GuideVisualField> Fields,
    string Body,
    string Status,
    string PrimaryAction = "",
    string SecondaryAction = "",
    int ActiveStage = 1);

public sealed record GuideStep(string Title, string Description, GuideScene Scene)
{
    /// <summary>
    /// راهنماهایی که «نمای تصویری» ندارند (راهنمای دستور کار، فروشگاه و مؤدیان) گام‌ها را بدون تصویر آموزشی
    /// می‌سازند. این سازندهٔ دوسیمه فقط برای سازگاری با همان راهنماهاست؛ در آن‌ها تصویر هرگز رندر نمی‌شود
    /// (چون <c>EnableViewModePicker</c> فعال نیست) و مقدار <see cref="Scene"/> صرفاً یک جای‌نگهدار خنثی است.
    /// </summary>
    public GuideStep(string title, string description) : this(title, description, NoIllustration) { }

    private static readonly GuideScene NoIllustration = new(
        GuideSceneKind.Form,
        "بدون تصویر آموزشی",
        "",
        Array.Empty<GuideVisualField>(),
        "",
        "");
}

public sealed record GuideLink(string Id, string Title);
