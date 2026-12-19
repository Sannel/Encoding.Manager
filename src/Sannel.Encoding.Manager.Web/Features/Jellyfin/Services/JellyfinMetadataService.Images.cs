using System.Text.Json.Nodes;
using Sannel.Encoding.Manager.Jellyfin;
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Dto;

namespace Sannel.Encoding.Manager.Web.Features.Jellyfin.Services;

/// <summary>Images: list an item's images, browse the providers' images, and download one onto an item or collection.</summary>
public sealed partial class JellyfinMetadataService
{
	/// <summary>Jellyfin's image types.</summary>
	internal static readonly IReadOnlyList<string> ImageTypes =
		["Primary", "Art", "Backdrop", "Banner", "Logo", "Thumb", "Disc", "Box", "Screenshot", "Menu", "Chapter", "BoxRear", "Profile"];

	/// <inheritdoc />
	public Task<JsonObject> GetItemImagesAsync(string server, string itemId, CancellationToken ct = default) =>
		this.CallAsync(server, async (client, _) =>
		{
			var item = await GetItemOrThrowAsync(client, itemId, ct);
			var images = await client.GetItemImagesJsonAsync(item["Id"]?.GetValue<string>() ?? itemId, ct);
			return new JsonObject
			{
				["ItemId"] = item["Id"]?.DeepClone(),
				["Name"] = item["Name"]?.DeepClone(),
				["Type"] = item["Type"]?.DeepClone(),
				["Images"] = new JsonArray(images.OfType<JsonObject>().Select(i => (JsonNode)new JsonObject
				{
					["ImageType"] = i["ImageType"]?.DeepClone(),
					["ImageIndex"] = i["ImageIndex"]?.DeepClone(),
					["Width"] = i["Width"]?.DeepClone(),
					["Height"] = i["Height"]?.DeepClone(),
					["Path"] = i["Path"]?.DeepClone(),
				}).ToArray()),
			};
		}, ct);

	/// <inheritdoc />
	public Task<JsonObject> GetRemoteImagesAsync(string server, string itemId, string? imageType, string? providerName, bool includeAllLanguages, int skip, int take, CancellationToken ct = default) =>
		this.CallAsync(server, async (client, _) =>
		{
			var type = string.IsNullOrWhiteSpace(imageType) ? null : ImageType(imageType);
			var item = await GetItemOrThrowAsync(client, itemId, ct);
			var result = await client.GetRemoteImagesJsonAsync(
				item["Id"]?.GetValue<string>() ?? itemId,
				type,
				string.IsNullOrWhiteSpace(providerName) ? null : providerName.Trim(),
				includeAllLanguages,
				Math.Max(0, skip),
				Math.Clamp(take, 1, 100),
				ct);
			return new JsonObject
			{
				["ItemId"] = item["Id"]?.DeepClone(),
				["Name"] = item["Name"]?.DeepClone(),
				["TotalRecordCount"] = result["TotalRecordCount"]?.DeepClone(),
				["Providers"] = result["Providers"]?.DeepClone(),
				["Images"] = new JsonArray((result["Images"] as JsonArray ?? []).OfType<JsonObject>().Select(i => (JsonNode)new JsonObject
				{
					["Type"] = i["Type"]?.DeepClone(),
					["ProviderName"] = i["ProviderName"]?.DeepClone(),
					["Url"] = i["Url"]?.DeepClone(),
					["ThumbnailUrl"] = i["ThumbnailUrl"]?.DeepClone(),
					["Width"] = i["Width"]?.DeepClone(),
					["Height"] = i["Height"]?.DeepClone(),
					["Language"] = i["Language"]?.DeepClone(),
					["CommunityRating"] = i["CommunityRating"]?.DeepClone(),
					["VoteCount"] = i["VoteCount"]?.DeepClone(),
				}).ToArray()),
			};
		}, ct);

	/// <inheritdoc />
	public Task<Guid> SetImageFromUrlAsync(string server, string itemId, string imageType, string imageUrl, JellyfinChangeAuthor author, CancellationToken ct = default) =>
		this.CallAsync(server, async (client, resolved) =>
		{
			var type = ImageType(imageType);
			if (!Uri.TryCreate(imageUrl?.Trim(), UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
			{
				throw new JellyfinMetadataException("imageUrl must be an http or https URL (e.g. a Url from get_jellyfin_remote_images).");
			}

			var item = await GetItemOrThrowAsync(client, itemId, ct);
			var key = item["Id"]?.GetValue<string>() ?? itemId;
			var before = await PreviousImagesAsync(client, key, type, ct);
			await client.DownloadRemoteImageAsync(key, type, url.AbsoluteUri, ct);
			var details = new JsonObject
			{
				["imageType"] = type,
				["imageUrl"] = url.AbsoluteUri,
				["previous"] = before,
			};
			return await this.LogAsync(resolved, item, "SetImage", details, author);
		}, ct);

	/// <summary>Largest image <see cref="UploadImageAsync"/> sends.</summary>
	internal const int MaxUploadBytes = 20 * 1024 * 1024;

	/// <inheritdoc />
	public Task<Guid> UploadImageAsync(string server, string itemId, string imageType, byte[] image, string source, JellyfinChangeAuthor author, CancellationToken ct = default) =>
		this.CallAsync(server, async (client, resolved) =>
		{
			var type = ImageType(imageType);
			if (image is null || image.Length == 0)
			{
				throw new JellyfinMetadataException("The image is empty.");
			}

			if (image.Length > MaxUploadBytes)
			{
				throw new JellyfinMetadataException($"The image is larger than {MaxUploadBytes / (1024 * 1024)} MB.");
			}

			var contentType = DetectImageContentType(image)
				?? throw new JellyfinMetadataException("The file is not a JPEG, PNG or WebP image.");
			var item = await GetItemOrThrowAsync(client, itemId, ct);
			var key = item["Id"]?.GetValue<string>() ?? itemId;
			var before = await PreviousImagesAsync(client, key, type, ct);
			await client.UploadImageAsync(key, type, image, contentType, ct);
			var details = new JsonObject
			{
				["imageType"] = type,
				["uploadedFrom"] = source,
				["bytes"] = image.Length,
				["previous"] = before,
			};
			return await this.LogAsync(resolved, item, "SetImage", details, author);
		}, ct);

	/// <summary>The image's content type from its first bytes, or null when it is not a JPEG, PNG or WebP.</summary>
	internal static string? DetectImageContentType(ReadOnlySpan<byte> data) =>
		data switch
		{
			[0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
			[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, ..] => "image/png",
			[0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..] => "image/webp",
			_ => null,
		};

	private static async Task<JsonArray> PreviousImagesAsync(IJellyfinClient client, string itemId, string type, CancellationToken ct) =>
		new((await client.GetItemImagesJsonAsync(itemId, ct)).OfType<JsonObject>()
			.Where(i => string.Equals(i["ImageType"]?.GetValue<string>(), type, StringComparison.OrdinalIgnoreCase))
			.Select(i => (JsonNode)new JsonObject { ["imageIndex"] = i["ImageIndex"]?.DeepClone(), ["path"] = i["Path"]?.DeepClone() })
			.ToArray());

	private static string ImageType(string value) =>
		ImageTypes.FirstOrDefault(t => string.Equals(t, value?.Trim(), StringComparison.OrdinalIgnoreCase))
			?? throw new JellyfinMetadataException($"imageType must be one of {string.Join(", ", ImageTypes)}.");
}
