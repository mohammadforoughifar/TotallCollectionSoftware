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

public sealed record GuideStep(string Title, string Description, GuideScene Scene);
public sealed record GuideLink(string Id, string Title);
