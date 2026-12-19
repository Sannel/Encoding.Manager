using Sannel.Encoding.Manager.Web.Features.Jellyfin.Dto;

namespace Sannel.Encoding.Manager.Web.Features.Jellyfin.Services;

/// <summary>
/// Single-use, short-lived tokens for uploading one image to one Jellyfin item over HTTP
/// (<c>POST api/jellyfin/image-uploads/{token}</c>), so an MCP client can send an image file without putting its bytes
/// in a tool call. Kept in memory: a restart discards every open token.
/// </summary>
public interface IJellyfinImageUploadTokens
{
	/// <summary>How long a token stays valid.</summary>
	TimeSpan Lifetime { get; }

	/// <summary>Creates a token for this upload.</summary>
	string Create(string server, string itemId, string imageType, JellyfinChangeAuthor author);

	/// <summary>Removes the token and returns its upload, or null when it is unknown, already used or expired.</summary>
	PendingImageUpload? Take(string token);
}
