namespace Sannel.Encoding.Manager.Web.Features.Jellyfin.Dto;

/// <summary>An image upload that <c>create_jellyfin_image_upload</c> allowed: where the image goes, who asked, and until when.</summary>
public sealed record PendingImageUpload(string Server, string ItemId, string ImageType, JellyfinChangeAuthor Author, DateTimeOffset ExpiresAt);
