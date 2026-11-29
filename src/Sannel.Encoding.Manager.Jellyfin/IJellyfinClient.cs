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
}
