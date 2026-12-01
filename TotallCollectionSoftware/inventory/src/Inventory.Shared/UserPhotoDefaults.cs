using System.Text;

namespace Inventory.Shared;

/// <summary>
/// One built-in, non-personal avatar for missing user photos in API and UI.
/// No upload/seed/static-file dependency and no user identity or photo is stored here.
/// </summary>
public static class UserPhotoDefaults
{
    public const string ContentType = "image/svg+xml";
    public const string Svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"128\" height=\"128\" viewBox=\"0 0 128 128\"><rect width=\"128\" height=\"128\" rx=\"24\" fill=\"#e8edfa\"/><circle cx=\"64\" cy=\"45\" r=\"22\" fill=\"#7889b5\"/><path d=\"M22 121v-10a42 36 0 0 1 84 0v10z\" fill=\"#7889b5\"/></svg>";
    public static string DataUrl { get; } = "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(Svg));
    public static byte[] GetBytes() => Encoding.UTF8.GetBytes(Svg);

    // Guard against retrying the default itself. Keep handlers attached because
    // Blazor can reuse this img for another identity/photo after a prior failure.
    public const string ErrorHandler = "if(this.src!==this.dataset.defaultAvatar){this.src=this.dataset.defaultAvatar;}";
    // Older APIs/cached responses used a white 1x1 image with HTTP 200, so onerror
    // alone cannot repair them. Genuine uploaded user photos are normalized to 300px.
    public const string LoadHandler = "if(this.naturalWidth===1&&this.naturalHeight===1&&this.src!==this.dataset.defaultAvatar){this.src=this.dataset.defaultAvatar;}";
}
