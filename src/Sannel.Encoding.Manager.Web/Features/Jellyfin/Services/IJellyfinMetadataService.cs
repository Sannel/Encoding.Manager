using System.Text.Json.Nodes;
using Sannel.Encoding.Manager.Jellyfin.Dto;
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Dto;
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Entities;

namespace Sannel.Encoding.Manager.Web.Features.Jellyfin.Services;

/// <summary>
/// Reads and edits item metadata on the configured Jellyfin servers (used by the MCP Jellyfin tools). Every change —
/// field edits, re-identify, refreshes and library scans — is written to the <see cref="JellyfinMetadataChange"/> log.
/// Servers are addressed by id or (case-insensitive) name. Failures throw <see cref="JellyfinMetadataException"/>.
/// </summary>
public interface IJellyfinMetadataService
{
	Task<JellyfinServer> ResolveServerAsync(string server, CancellationToken ct = default);

	Task<JsonArray> GetLibrariesAsync(string server, CancellationToken ct = default);

	/// <summary>Searches items; returns { totalRecordCount, items: [summary…] }.</summary>
	Task<JsonObject> SearchItemsAsync(string server, GetItemsRequest request, CancellationToken ct = default);

	/// <summary>The item's context and editable metadata.</summary>
	Task<JsonObject> GetItemAsync(string server, string itemId, CancellationToken ct = default);

	/// <summary>Valid parental ratings and external-id providers for the item.</summary>
	Task<JsonObject> GetMetadataOptionsAsync(string server, string itemId, CancellationToken ct = default);

	Task<JellyfinItemUpdateResult> UpdateItemAsync(string server, string itemId, JellyfinItemChanges changes, JellyfinChangeAuthor author, CancellationToken ct = default);

	/// <summary>Searches the metadata providers for matches (Movie, Series, BoxSet, MusicVideo, Trailer, …).</summary>
	Task<JsonArray> RemoteSearchAsync(string server, string itemId, string? name, int? year, IReadOnlyDictionary<string, string>? providerIds, string? searchProviderName, CancellationToken ct = default);

	/// <summary>Re-identifies the item as the match with these provider ids (Jellyfin then refreshes it).</summary>
	Task<Guid> ApplyRemoteMatchAsync(string server, string itemId, IReadOnlyDictionary<string, string> providerIds, string? name, int? year, string? searchProviderName, bool replaceAllImages, JellyfinChangeAuthor author, CancellationToken ct = default);

	Task<Guid> RefreshItemAsync(string server, string itemId, string metadataRefreshMode, string imageRefreshMode, bool replaceAllMetadata, bool replaceAllImages, JellyfinChangeAuthor author, CancellationToken ct = default);

	Task<Guid> RefreshLibraryAsync(string server, JellyfinChangeAuthor author, CancellationToken ct = default);

	/// <summary>
	/// Adds items to (<paramref name="add"/> true) or removes them from a collection (BoxSet). Every item must exist; items
	/// already in (or not in) the collection are skipped. Logged as "AddToCollection" / "RemoveFromCollection".
	/// </summary>
	Task<JellyfinCollectionChangeResult> ChangeCollectionAsync(string server, string collectionId, IReadOnlyList<string> itemIds, bool add, JellyfinChangeAuthor author, CancellationToken ct = default);

	/// <summary>
	/// Creates a collection (BoxSet) named <paramref name="name"/> holding the items. Refuses a name that another
	/// collection already has, and checks every item exists first. Logged as "CreateCollection".
	/// </summary>
	Task<JellyfinCollectionCreateResult> CreateCollectionAsync(string server, string name, IReadOnlyList<string> itemIds, JellyfinChangeAuthor author, CancellationToken ct = default);

	/// <summary>
	/// Creates a playlist owned by <paramref name="user"/> (name or id; default the first enabled administrator) holding
	/// the items. Logged as "CreatePlaylist".
	/// </summary>
	Task<JsonObject> CreatePlaylistAsync(string server, string name, IReadOnlyList<string> itemIds, string? user, bool isPublic, JellyfinChangeAuthor author, CancellationToken ct = default);

	/// <summary>A playlist's entries in order, each with its PlaylistItemId (read as a user who can see the playlist).</summary>
	Task<JsonObject> GetPlaylistItemsAsync(string server, string playlistId, CancellationToken ct = default);

	/// <summary>Appends items to a playlist; items already in it are skipped unless <paramref name="allowDuplicates"/>. Logged as "AddToPlaylist".</summary>
	Task<JsonObject> AddToPlaylistAsync(string server, string playlistId, IReadOnlyList<string> itemIds, bool allowDuplicates, JellyfinChangeAuthor author, CancellationToken ct = default);

	/// <summary>Moves an entry (its item id or PlaylistItemId) to a zero-based position. Logged as "MovePlaylistItem".</summary>
	Task<JsonObject> MovePlaylistItemAsync(string server, string playlistId, string entryId, int newIndex, JellyfinChangeAuthor author, CancellationToken ct = default);

	/// <summary>Renames a playlist and/or makes it public or private. Logged as "UpdatePlaylist".</summary>
	Task<JsonObject> UpdatePlaylistAsync(string server, string playlistId, string? name, bool? isPublic, JellyfinChangeAuthor author, CancellationToken ct = default);

	/// <summary>The item's current images (type, index, size, path).</summary>
	Task<JsonObject> GetItemImagesAsync(string server, string itemId, CancellationToken ct = default);

	/// <summary>Images the metadata providers offer for the item, optionally of one type or from one provider.</summary>
	Task<JsonObject> GetRemoteImagesAsync(string server, string itemId, string? imageType, string? providerName, bool includeAllLanguages, int skip, int take, CancellationToken ct = default);

	/// <summary>
	/// Has Jellyfin download the image at <paramref name="imageUrl"/> and set it as the item's <paramref name="imageType"/>
	/// image. Logged as "SetImage" with the images of that type it had before.
	/// </summary>
	Task<Guid> SetImageFromUrlAsync(string server, string itemId, string imageType, string imageUrl, JellyfinChangeAuthor author, CancellationToken ct = default);

	/// <summary>
	/// Uploads <paramref name="image"/> (JPEG, PNG or WebP) as the item's <paramref name="imageType"/> image, for an image
	/// Jellyfin cannot download itself. <paramref name="source"/> says where it came from. Logged as "SetImage" with the
	/// images of that type it had before.
	/// </summary>
	Task<Guid> UploadImageAsync(string server, string itemId, string imageType, byte[] image, string source, JellyfinChangeAuthor author, CancellationToken ct = default);

	/// <summary>Newest first. Filters are optional.</summary>
	Task<IReadOnlyList<JellyfinMetadataChange>> GetChangesAsync(Guid? serverId, string? itemId, int skip, int take, CancellationToken ct = default);
}
