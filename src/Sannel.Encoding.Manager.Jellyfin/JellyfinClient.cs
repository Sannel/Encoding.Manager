using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Web;
using Sannel.Encoding.Manager.Jellyfin.Dto;

namespace Sannel.Encoding.Manager.Jellyfin;

public class JellyfinClient : IJellyfinClient
{
	private readonly HttpClient _httpClient;
	private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

	public JellyfinClient(HttpClient httpClient) =>
		this._httpClient = httpClient;

	public async Task<JellyfinSystemInfo?> GetSystemInfoAsync(CancellationToken ct = default) =>
		await this._httpClient.GetFromJsonAsync<JellyfinSystemInfo>("System/Info", JsonOptions, ct).ConfigureAwait(false);

	public async Task<ItemsResponse> GetItemsAsync(GetItemsRequest request, CancellationToken ct = default)
	{
		var url = $"Items?{BuildItemsQuery(request)}";
		return await this._httpClient.GetFromJsonAsync<ItemsResponse>(url, JsonOptions, ct).ConfigureAwait(false)
			?? new ItemsResponse();
	}

	/// <summary>Builds the GET /Items query string (shared by the library-wide and per-user item queries).</summary>
	internal static string BuildItemsQuery(GetItemsRequest request)
	{
		var query = HttpUtility.ParseQueryString(string.Empty);
		query["Recursive"] = request.Recursive.ToString();
		query["Fields"] = request.Fields;

		void AddIfSet(string name, string? value)
		{
			if (!string.IsNullOrEmpty(value))
			{
				query[name] = value;
			}
		}

		static string? Bool(bool? value) => value?.ToString().ToLowerInvariant();

		AddIfSet("IncludeItemTypes", request.IncludeItemTypes);
		AddIfSet("ParentId", request.ParentId);
		AddIfSet("SearchTerm", request.SearchTerm);
		AddIfSet("StartIndex", request.StartIndex?.ToString(System.Globalization.CultureInfo.InvariantCulture));
		AddIfSet("Limit", request.Limit?.ToString(System.Globalization.CultureInfo.InvariantCulture));
		AddIfSet("AnyProviderIdEquals", request.AnyProviderIdEquals);
		AddIfSet("HasOverview", Bool(request.HasOverview));
		AddIfSet("HasImdbId", Bool(request.HasImdbId));
		AddIfSet("HasTmdbId", Bool(request.HasTmdbId));
		AddIfSet("HasTvdbId", Bool(request.HasTvdbId));
		AddIfSet("IsLocked", Bool(request.IsLocked));
		AddIfSet("SortBy", request.SortBy);
		AddIfSet("EnableTotalRecordCount", Bool(request.EnableTotalRecordCount));
		return query.ToString() ?? string.Empty;
	}

	public async Task<JsonObject> GetItemsJsonAsync(GetItemsRequest request, CancellationToken ct = default)
	{
		using var response = await this._httpClient.GetAsync($"Items?{BuildItemsQuery(request)}", ct).ConfigureAwait(false);
		await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
		return await response.Content.ReadFromJsonAsync<JsonObject>(JsonOptions, ct).ConfigureAwait(false) ?? [];
	}

	public async Task<JsonObject?> GetItemJsonAsync(string itemId, string userId, CancellationToken ct = default)
	{
		// With an API key (no user session) Jellyfin answers 400 unless the user to read the item as is named.
		var url = $"Items/{HttpUtility.UrlEncode(itemId)}?userId={HttpUtility.UrlEncode(userId)}";
		using var response = await this._httpClient.GetAsync(url, ct).ConfigureAwait(false);
		if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
		{
			return null;
		}

		response.EnsureSuccessStatusCode();
		return await response.Content.ReadFromJsonAsync<JsonObject>(JsonOptions, ct).ConfigureAwait(false);
	}

	public async Task UpdateItemJsonAsync(string itemId, JsonObject item, CancellationToken ct = default)
	{
		using var response = await this._httpClient.PostAsJsonAsync($"Items/{HttpUtility.UrlEncode(itemId)}", item, JsonOptions, ct).ConfigureAwait(false);
		await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
	}

	public async Task<JsonObject?> GetMetadataEditorInfoAsync(string itemId, CancellationToken ct = default)
	{
		using var response = await this._httpClient.GetAsync($"Items/{HttpUtility.UrlEncode(itemId)}/MetadataEditor", ct).ConfigureAwait(false);
		if (response.StatusCode == HttpStatusCode.NotFound)
		{
			return null;
		}

		await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
		return await response.Content.ReadFromJsonAsync<JsonObject>(JsonOptions, ct).ConfigureAwait(false);
	}

	public async Task<JsonArray> RemoteSearchAsync(string itemType, JsonObject query, CancellationToken ct = default)
	{
		using var response = await this._httpClient.PostAsJsonAsync($"Items/RemoteSearch/{HttpUtility.UrlEncode(itemType)}", query, JsonOptions, ct).ConfigureAwait(false);
		await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
		return await response.Content.ReadFromJsonAsync<JsonArray>(JsonOptions, ct).ConfigureAwait(false) ?? [];
	}

	public async Task ApplyRemoteSearchResultAsync(string itemId, JsonObject searchResult, bool replaceAllImages, CancellationToken ct = default)
	{
		var url = $"Items/RemoteSearch/Apply/{HttpUtility.UrlEncode(itemId)}?replaceAllImages={replaceAllImages.ToString().ToLowerInvariant()}";
		using var response = await this._httpClient.PostAsJsonAsync(url, searchResult, JsonOptions, ct).ConfigureAwait(false);
		await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
	}

	public async Task RefreshItemAsync(string itemId, string metadataRefreshMode, string imageRefreshMode, bool replaceAllMetadata, bool replaceAllImages, CancellationToken ct = default)
	{
		var query = HttpUtility.ParseQueryString(string.Empty);
		query["metadataRefreshMode"] = metadataRefreshMode;
		query["imageRefreshMode"] = imageRefreshMode;
		query["replaceAllMetadata"] = replaceAllMetadata.ToString().ToLowerInvariant();
		query["replaceAllImages"] = replaceAllImages.ToString().ToLowerInvariant();
		using var response = await this._httpClient.PostAsync($"Items/{HttpUtility.UrlEncode(itemId)}/Refresh?{query}", null, ct).ConfigureAwait(false);
		await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
	}

	public async Task AddToCollectionAsync(string collectionId, IEnumerable<string> itemIds, CancellationToken ct = default)
	{
		using var response = await this._httpClient.PostAsync(CollectionItemsUrl(collectionId, itemIds), null, ct).ConfigureAwait(false);
		await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
	}

	public async Task RemoveFromCollectionAsync(string collectionId, IEnumerable<string> itemIds, CancellationToken ct = default)
	{
		using var response = await this._httpClient.DeleteAsync(CollectionItemsUrl(collectionId, itemIds), ct).ConfigureAwait(false);
		await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
	}

	public async Task<string> CreateCollectionAsync(string name, IEnumerable<string> itemIds, CancellationToken ct = default)
	{
		var url = $"Collections?name={HttpUtility.UrlEncode(name)}&ids={HttpUtility.UrlEncode(string.Join(',', itemIds))}";
		using var response = await this._httpClient.PostAsync(url, null, ct).ConfigureAwait(false);
		await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
		var created = await response.Content.ReadFromJsonAsync<JsonObject>(JsonOptions, ct).ConfigureAwait(false);
		return created?["Id"]?.GetValue<string>()
			?? throw new HttpRequestException("Jellyfin created the collection but did not return its id.");
	}

	public async Task<string> CreatePlaylistAsync(JsonObject request, CancellationToken ct = default)
	{
		using var response = await this._httpClient.PostAsJsonAsync("Playlists", request, JsonOptions, ct).ConfigureAwait(false);
		await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
		var created = await response.Content.ReadFromJsonAsync<JsonObject>(JsonOptions, ct).ConfigureAwait(false);
		return created?["Id"]?.GetValue<string>()
			?? throw new HttpRequestException("Jellyfin created the playlist but did not return its id.");
	}

	public async Task UpdatePlaylistAsync(string playlistId, JsonObject request, CancellationToken ct = default)
	{
		using var response = await this._httpClient.PostAsJsonAsync($"Playlists/{HttpUtility.UrlEncode(playlistId)}", request, JsonOptions, ct).ConfigureAwait(false);
		await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
	}

	public async Task<JsonObject> GetPlaylistItemsJsonAsync(string playlistId, string userId, CancellationToken ct = default)
	{
		var url = $"Playlists/{HttpUtility.UrlEncode(playlistId)}/Items?userId={HttpUtility.UrlEncode(userId)}&fields=Path";
		using var response = await this._httpClient.GetAsync(url, ct).ConfigureAwait(false);
		await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
		return await response.Content.ReadFromJsonAsync<JsonObject>(JsonOptions, ct).ConfigureAwait(false) ?? [];
	}

	public async Task AddToPlaylistAsync(string playlistId, IEnumerable<string> itemIds, string userId, CancellationToken ct = default)
	{
		var url = $"Playlists/{HttpUtility.UrlEncode(playlistId)}/Items?ids={HttpUtility.UrlEncode(string.Join(',', itemIds))}&userId={HttpUtility.UrlEncode(userId)}";
		using var response = await this._httpClient.PostAsync(url, null, ct).ConfigureAwait(false);
		await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
	}

	public async Task MovePlaylistItemAsync(string playlistId, string playlistItemId, int newIndex, CancellationToken ct = default)
	{
		var url = $"Playlists/{HttpUtility.UrlEncode(playlistId)}/Items/{HttpUtility.UrlEncode(playlistItemId)}/Move/{newIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
		using var response = await this._httpClient.PostAsync(url, null, ct).ConfigureAwait(false);
		await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
	}

	public async Task<JsonArray> GetItemImagesJsonAsync(string itemId, CancellationToken ct = default)
	{
		using var response = await this._httpClient.GetAsync($"Items/{HttpUtility.UrlEncode(itemId)}/Images", ct).ConfigureAwait(false);
		await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
		return await response.Content.ReadFromJsonAsync<JsonArray>(JsonOptions, ct).ConfigureAwait(false) ?? [];
	}

	public async Task<JsonObject> GetRemoteImagesJsonAsync(string itemId, string? imageType, string? providerName, bool includeAllLanguages, int startIndex, int limit, CancellationToken ct = default)
	{
		var query = HttpUtility.ParseQueryString(string.Empty);
		if (!string.IsNullOrEmpty(imageType))
		{
			query["type"] = imageType;
		}

		if (!string.IsNullOrEmpty(providerName))
		{
			query["providerName"] = providerName;
		}

		query["includeAllLanguages"] = includeAllLanguages.ToString().ToLowerInvariant();
		query["startIndex"] = startIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
		query["limit"] = limit.ToString(System.Globalization.CultureInfo.InvariantCulture);
		using var response = await this._httpClient.GetAsync($"Items/{HttpUtility.UrlEncode(itemId)}/RemoteImages?{query}", ct).ConfigureAwait(false);
		await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
		return await response.Content.ReadFromJsonAsync<JsonObject>(JsonOptions, ct).ConfigureAwait(false) ?? [];
	}

	public async Task DownloadRemoteImageAsync(string itemId, string imageType, string imageUrl, CancellationToken ct = default)
	{
		var url = $"Items/{HttpUtility.UrlEncode(itemId)}/RemoteImages/Download?type={HttpUtility.UrlEncode(imageType)}&imageUrl={HttpUtility.UrlEncode(imageUrl)}";
		using var response = await this._httpClient.PostAsync(url, null, ct).ConfigureAwait(false);
		await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
	}

	public async Task UploadImageAsync(string itemId, string imageType, byte[] image, string contentType, CancellationToken ct = default)
	{
		using var content = new StringContent(Convert.ToBase64String(image));
		content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
		using var response = await this._httpClient.PostAsync($"Items/{HttpUtility.UrlEncode(itemId)}/Images/{HttpUtility.UrlEncode(imageType)}", content, ct).ConfigureAwait(false);
		await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
	}

	private static string CollectionItemsUrl(string collectionId, IEnumerable<string> itemIds) =>
		$"Collections/{HttpUtility.UrlEncode(collectionId)}/Items?ids={HttpUtility.UrlEncode(string.Join(',', itemIds))}";

	/// <summary>Like EnsureSuccessStatusCode, but keeps Jellyfin's error text so callers (and the AI) see why a call failed.</summary>
	private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
	{
		if (response.IsSuccessStatusCode)
		{
			return;
		}

		var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
		if (body.Length > 500)
		{
			body = body[..500];
		}

		throw new HttpRequestException(
			$"Jellyfin returned {(int)response.StatusCode} {response.ReasonPhrase}{(string.IsNullOrWhiteSpace(body) ? string.Empty : ": " + body)}",
			null,
			response.StatusCode);
	}

	public async Task<JellyfinItem?> GetItemAsync(string itemId, string? userId = null, CancellationToken ct = default)
	{
		var fields = "ProviderIds,SeriesProviderIds,Path";
		var url = userId is not null
			? $"Users/{HttpUtility.UrlEncode(userId)}/Items/{HttpUtility.UrlEncode(itemId)}?Fields={fields}"
			: $"Items/{HttpUtility.UrlEncode(itemId)}?Fields={fields}";
		return await this._httpClient.GetFromJsonAsync<JellyfinItem>(url, JsonOptions, ct).ConfigureAwait(false);
	}

	public async Task DownloadItemAsync(string itemId, Stream destination, CancellationToken ct = default)
	{
		var url = $"Items/{HttpUtility.UrlEncode(itemId)}/Download";
		using var response = await this._httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
		response.EnsureSuccessStatusCode();
		await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
		await stream.CopyToAsync(destination, ct).ConfigureAwait(false);
	}

	public async Task RefreshLibraryAsync(CancellationToken ct = default)
	{
		var response = await this._httpClient.PostAsync("Library/Refresh", null, ct).ConfigureAwait(false);
		response.EnsureSuccessStatusCode();
	}

	public async Task<IReadOnlyList<JellyfinVirtualFolder>> GetVirtualFoldersAsync(CancellationToken ct = default) =>
		await this._httpClient.GetFromJsonAsync<List<JellyfinVirtualFolder>>("Library/VirtualFolders", JsonOptions, ct).ConfigureAwait(false)
			?? [];

	public async Task<IReadOnlyList<JellyfinUser>> GetUsersAsync(CancellationToken ct = default) =>
		await this._httpClient.GetFromJsonAsync<List<JellyfinUser>>("Users", JsonOptions, ct).ConfigureAwait(false)
			?? [];

	public async Task<ItemsResponse> GetUserItemsAsync(string userId, GetItemsRequest request, CancellationToken ct = default)
	{
		var url = $"Users/{HttpUtility.UrlEncode(userId)}/Items?{BuildItemsQuery(request)}";
		return await this._httpClient.GetFromJsonAsync<ItemsResponse>(url, JsonOptions, ct).ConfigureAwait(false)
			?? new ItemsResponse();
	}

	public async Task<JellyfinUserData?> GetUserDataAsync(string userId, string itemId, CancellationToken ct = default)
	{
		var url = $"Users/{HttpUtility.UrlEncode(userId)}/Items/{HttpUtility.UrlEncode(itemId)}?Fields=UserData";
		var item = await this._httpClient.GetFromJsonAsync<JellyfinItem>(url, JsonOptions, ct).ConfigureAwait(false);
		return item?.UserData;
	}

	public async Task MarkPlayedAsync(string userId, string itemId, DateTimeOffset? datePlayed = null, CancellationToken ct = default)
	{
		var url = $"Users/{HttpUtility.UrlEncode(userId)}/PlayedItems/{HttpUtility.UrlEncode(itemId)}";
		if (datePlayed.HasValue)
		{
			url += $"?DatePlayed={Uri.EscapeDataString(datePlayed.Value.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"))}";
		}

		var response = await this._httpClient.PostAsync(url, null, ct).ConfigureAwait(false);
		response.EnsureSuccessStatusCode();
	}

	public async Task MarkUnplayedAsync(string userId, string itemId, CancellationToken ct = default)
	{
		var url = $"Users/{HttpUtility.UrlEncode(userId)}/PlayedItems/{HttpUtility.UrlEncode(itemId)}";
		var response = await this._httpClient.DeleteAsync(url, ct).ConfigureAwait(false);
		response.EnsureSuccessStatusCode();
	}

	public async Task UpdatePlaybackPositionAsync(string userId, string itemId, long positionTicks, DateTimeOffset? lastPlayedDate = null, CancellationToken ct = default)
	{
		var url = $"Users/{HttpUtility.UrlEncode(userId)}/Items/{HttpUtility.UrlEncode(itemId)}/UserData";
		var payload = new { PlaybackPositionTicks = positionTicks, LastPlayedDate = lastPlayedDate?.UtcDateTime };
		var response = await this._httpClient.PostAsJsonAsync(url, payload, JsonOptions, ct).ConfigureAwait(false);
		response.EnsureSuccessStatusCode();
	}

	public async Task UpdateItemAsync(string itemId, JellyfinSeriesUpdateRequest request, CancellationToken ct = default)
	{
		var url = $"Items/{HttpUtility.UrlEncode(itemId)}";
		var response = await this._httpClient.PostAsJsonAsync(url, request, JsonOptions, ct).ConfigureAwait(false);
		response.EnsureSuccessStatusCode();
	}
}
