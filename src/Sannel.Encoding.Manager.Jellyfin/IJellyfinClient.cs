using System.Text.Json.Nodes;
using Sannel.Encoding.Manager.Jellyfin.Dto;

namespace Sannel.Encoding.Manager.Jellyfin;

public interface IJellyfinClient
{
	Task<JellyfinSystemInfo?> GetSystemInfoAsync(CancellationToken ct = default);
	Task<ItemsResponse> GetItemsAsync(GetItemsRequest request, CancellationToken ct = default);
	Task<JellyfinItem?> GetItemAsync(string itemId, string? userId = null, CancellationToken ct = default);
	Task DownloadItemAsync(string itemId, Stream destination, CancellationToken ct = default);
	Task RefreshLibraryAsync(CancellationToken ct = default);
	Task<IReadOnlyList<JellyfinVirtualFolder>> GetVirtualFoldersAsync(CancellationToken ct = default);
	Task<IReadOnlyList<JellyfinUser>> GetUsersAsync(CancellationToken ct = default);
	Task<ItemsResponse> GetUserItemsAsync(string userId, GetItemsRequest request, CancellationToken ct = default);
	Task<JellyfinUserData?> GetUserDataAsync(string userId, string itemId, CancellationToken ct = default);
	Task MarkPlayedAsync(string userId, string itemId, DateTimeOffset? datePlayed = null, CancellationToken ct = default);
	Task MarkUnplayedAsync(string userId, string itemId, CancellationToken ct = default);
	Task UpdatePlaybackPositionAsync(string userId, string itemId, long positionTicks, DateTimeOffset? lastPlayedDate = null, CancellationToken ct = default);
	Task UpdateItemAsync(string itemId, JellyfinSeriesUpdateRequest request, CancellationToken ct = default);

	/// <summary>GET /Items as raw JSON (BaseItemDtoQueryResult: Items, TotalRecordCount, StartIndex).</summary>
	Task<JsonObject> GetItemsJsonAsync(GetItemsRequest request, CancellationToken ct = default);

	/// <summary>
	/// GET /Items/{itemId}?userId=…: the item's full BaseItemDto as JSON, or null when it does not exist. API-key requests
	/// must name a user (an administrator sees every library).
	/// </summary>
	Task<JsonObject?> GetItemJsonAsync(string itemId, string userId, CancellationToken ct = default);

	/// <summary>
	/// POST /Items/{itemId}: saves the item's metadata. Send the complete item from <see cref="GetItemJsonAsync"/> with only
	/// the intended fields changed. Jellyfin copies the editable fields from the body, so omitted ones may be cleared.
	/// </summary>
	Task UpdateItemJsonAsync(string itemId, JsonObject item, CancellationToken ct = default);

	/// <summary>GET /Items/{itemId}/MetadataEditor: allowed ratings, countries, cultures and external id providers.</summary>
	Task<JsonObject?> GetMetadataEditorInfoAsync(string itemId, CancellationToken ct = default);

	/// <summary>POST /Items/RemoteSearch/{itemType} (Movie, Series, BoxSet, MusicVideo, Trailer, …): metadata provider matches.</summary>
	Task<JsonArray> RemoteSearchAsync(string itemType, JsonObject query, CancellationToken ct = default);

	/// <summary>POST /Items/RemoteSearch/Apply/{itemId}: re-identifies the item as the given RemoteSearchResult.</summary>
	Task ApplyRemoteSearchResultAsync(string itemId, JsonObject searchResult, bool replaceAllImages, CancellationToken ct = default);

	/// <summary>POST /Items/{itemId}/Refresh: queues a metadata/image refresh (modes: None, ValidationOnly, Default, FullRefresh).</summary>
	Task RefreshItemAsync(string itemId, string metadataRefreshMode, string imageRefreshMode, bool replaceAllMetadata, bool replaceAllImages, CancellationToken ct = default);

	/// <summary>POST /Collections/{collectionId}/Items?ids=…: adds items to a collection (BoxSet).</summary>
	Task AddToCollectionAsync(string collectionId, IEnumerable<string> itemIds, CancellationToken ct = default);

	/// <summary>DELETE /Collections/{collectionId}/Items?ids=…: removes items from a collection (BoxSet).</summary>
	Task RemoveFromCollectionAsync(string collectionId, IEnumerable<string> itemIds, CancellationToken ct = default);

	/// <summary>POST /Collections?name=…&amp;ids=…: creates a collection (BoxSet) holding the items; returns its id.</summary>
	Task<string> CreateCollectionAsync(string name, IEnumerable<string> itemIds, CancellationToken ct = default);

	/// <summary>POST /Playlists with a CreatePlaylistDto (Name, Ids, UserId, MediaType, IsPublic); returns the new playlist's id.</summary>
	Task<string> CreatePlaylistAsync(JsonObject request, CancellationToken ct = default);

	/// <summary>POST /Playlists/{playlistId}: updates a playlist from an UpdatePlaylistDto (only the fields sent change).</summary>
	Task UpdatePlaylistAsync(string playlistId, JsonObject request, CancellationToken ct = default);

	/// <summary>GET /Playlists/{playlistId}/Items?userId=…: the entries in order (each with its PlaylistItemId).</summary>
	Task<JsonObject> GetPlaylistItemsJsonAsync(string playlistId, string userId, CancellationToken ct = default);

	/// <summary>POST /Playlists/{playlistId}/Items?ids=…&amp;userId=…: appends items to a playlist.</summary>
	Task AddToPlaylistAsync(string playlistId, IEnumerable<string> itemIds, string userId, CancellationToken ct = default);

	/// <summary>POST /Playlists/{playlistId}/Items/{playlistItemId}/Move/{newIndex}: moves an entry to a zero-based position.</summary>
	Task MovePlaylistItemAsync(string playlistId, string playlistItemId, int newIndex, CancellationToken ct = default);

	/// <summary>GET /Items/{itemId}/Images: the item's current images (ImageInfo list).</summary>
	Task<JsonArray> GetItemImagesJsonAsync(string itemId, CancellationToken ct = default);

	/// <summary>GET /Items/{itemId}/RemoteImages: images the metadata providers offer for the item (RemoteImageResult).</summary>
	Task<JsonObject> GetRemoteImagesJsonAsync(string itemId, string? imageType, string? providerName, bool includeAllLanguages, int startIndex, int limit, CancellationToken ct = default);

	/// <summary>POST /Items/{itemId}/RemoteImages/Download?type=…&amp;imageUrl=…: Jellyfin downloads the image and sets it on the item.</summary>
	Task DownloadRemoteImageAsync(string itemId, string imageType, string imageUrl, CancellationToken ct = default);

	/// <summary>POST /Items/{itemId}/Images/{imageType}: uploads an image (sent base64-encoded, as Jellyfin expects) and sets it on the item.</summary>
	Task UploadImageAsync(string itemId, string imageType, byte[] image, string contentType, CancellationToken ct = default);
}
