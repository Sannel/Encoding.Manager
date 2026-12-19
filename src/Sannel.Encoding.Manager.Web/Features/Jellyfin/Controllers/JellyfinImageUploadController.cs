using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Services;

namespace Sannel.Encoding.Manager.Web.Features.Jellyfin.Controllers;

/// <summary>
/// Receives an image for a Jellyfin item. Anonymous, because the single-use token from the MCP tool
/// <c>create_jellyfin_image_upload</c> is the authorization: it names the server, item and image type and expires.
/// </summary>
[ApiController]
[Route("api/jellyfin/image-uploads")]
[AllowAnonymous]
public class JellyfinImageUploadController : ControllerBase
{
	private readonly IJellyfinImageUploadTokens _tokens;
	private readonly IJellyfinMetadataService _metadata;

	public JellyfinImageUploadController(IJellyfinImageUploadTokens tokens, IJellyfinMetadataService metadata)
	{
		this._tokens = tokens;
		this._metadata = metadata;
	}

	/// <summary>The request body is the image file itself (JPEG, PNG or WebP).</summary>
	[HttpPost("{token}")]
	[RequestSizeLimit(JellyfinMetadataService.MaxUploadBytes)]
	public async Task<IActionResult> UploadAsync(string token, CancellationToken ct)
	{
		var upload = this._tokens.Take(token);
		if (upload is null)
		{
			return this.NotFound(new { error = "Unknown, used or expired upload link. Create a new one with create_jellyfin_image_upload." });
		}

		using var buffer = new MemoryStream();
		await this.Request.Body.CopyToAsync(buffer, ct);
		try
		{
			var logId = await this._metadata.UploadImageAsync(upload.Server, upload.ItemId, upload.ImageType, buffer.ToArray(), "HTTP upload", upload.Author, ct);
			return this.Ok(new { itemId = upload.ItemId, imageType = upload.ImageType, status = "ImageSet", changeLogId = logId });
		}
		catch (JellyfinMetadataException ex)
		{
			return this.BadRequest(new { error = ex.Message });
		}
	}
}
