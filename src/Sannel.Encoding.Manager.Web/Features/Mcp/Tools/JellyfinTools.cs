using System.ComponentModel;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Sannel.Encoding.Manager.Jellyfin.Dto;
using Sannel.Encoding.Manager.Web.Features.Filesystem.Services;
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Dto;
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Services;
using Sannel.Encoding.Manager.Web.Features.Mcp.Services;

namespace Sannel.Encoding.Manager.Web.Features.Mcp.Tools;

/// <summary>
/// MCP tools that view and fix item metadata on the configured Jellyfin servers. Changes go through Jellyfin's own API
/// (no file access); every change is applied at once and recorded in the Jellyfin change log.
/// </summary>
[McpServerToolType]
public class JellyfinTools
{
	private const string ServerDescription = "Jellyfin server name or id (from list_jellyfin_servers).";
	private const string ItemDescription = "Jellyfin item id (from search_jellyfin_items).";

	private readonly IJellyfinMetadataService _metadata;
	private readonly IJellyfinServerService _servers;
	private readonly McpCaller _caller;
	private readonly IFilesystemService _filesystem;
	private readonly IJellyfinImageUploadTokens _uploadTokens;
	private readonly IHttpContextAccessor _httpContextAccessor;

	public JellyfinTools(
		IJellyfinMetadataService metadata,
		IJellyfinServerService servers,
		McpCaller caller,
		IFilesystemService filesystem,
		IJellyfinImageUploadTokens uploadTokens,
		IHttpContextAccessor httpContextAccessor)
	{
		this._metadata = metadata;
		this._servers = servers;
		this._caller = caller;
		this._filesystem = filesystem;
		this._uploadTokens = uploadTokens;
		this._httpContextAccessor = httpContextAccessor;
	}

	private JellyfinChangeAuthor Author => new(this._caller.DisplayName, this._caller.ObjectId, "MCP");

	[McpServerTool(Name = "list_jellyfin_servers", ReadOnly = true, Idempotent = true)]
	[Description("Lists the Jellyfin servers configured in Sannel Encoding Manager (no credentials).")]
	public async Task<JsonArray> ListServersAsync(CancellationToken ct)
	{
		var servers = await this._servers.GetAllServersAsync(ct);
		return new JsonArray(servers.Select(s => (JsonNode)new JsonObject
		{
			["Id"] = s.Id.ToString(),
			["Name"] = s.Name,
			["BaseUrl"] = s.BaseUrl,
			["IsSource"] = s.IsSource,
			["IsDestination"] = s.IsDestination,
		}).ToArray());
	}

	[McpServerTool(Name = "list_jellyfin_libraries", ReadOnly = true, Idempotent = true)]
	[Description("Lists a Jellyfin server's libraries (Id usable as search_jellyfin_items parentId, collection type, folder locations).")]
	public Task<JsonArray> ListLibrariesAsync(
		[Description(ServerDescription)] string server,
		CancellationToken ct) =>
		Run(() => this._metadata.GetLibrariesAsync(server, ct));

	[McpServerTool(Name = "search_jellyfin_items", ReadOnly = true, Idempotent = true)]
	[Description("""
		Searches a Jellyfin server's items, one page at a time. Each result has Id, Name, Type, year, series/season/episode
		numbers, Path, ProviderIds, Genres and HasOverview. Use the missing* filters to find items with incomplete metadata,
		and parentId to look inside a library, series or season.
		""")]
	public Task<JsonObject> SearchItemsAsync(
		[Description(ServerDescription)] string server,
		[Description("Text to search names for.")] string? searchTerm = null,
		[Description("Only items under this library / series / season / folder id.")] string? parentId = null,
		[Description("Comma-separated item types, e.g. \"Movie\", \"Series\", \"Season\", \"Episode\", \"BoxSet\".")] string? itemTypes = null,
		[Description("true = only items without an overview.")] bool? missingOverview = null,
		[Description("true = only items without an IMDb id.")] bool? missingImdbId = null,
		[Description("true = only items without a TMDb id.")] bool? missingTmdbId = null,
		[Description("true = only items without a TVDB id.")] bool? missingTvdbId = null,
		[Description("true = only locked items, false = only unlocked items.")] bool? isLocked = null,
		[Description("Sort, e.g. \"SortName\" (default), \"DateCreated\", \"PremiereDate\", \"ProductionYear\".")] string? sortBy = null,
		[Description("Items to skip (paging).")] int skip = 0,
		[Description("Items to return (1-200).")] int take = 50,
		CancellationToken ct = default) =>
		Run(() => this._metadata.SearchItemsAsync(server, new GetItemsRequest
		{
			Recursive = true,
			SearchTerm = string.IsNullOrWhiteSpace(searchTerm) ? null : searchTerm.Trim(),
			ParentId = string.IsNullOrWhiteSpace(parentId) ? null : parentId.Trim(),
			IncludeItemTypes = string.IsNullOrWhiteSpace(itemTypes) ? null : itemTypes.Replace(" ", string.Empty),
			HasOverview = missingOverview is true ? false : null,
			HasImdbId = missingImdbId is true ? false : null,
			HasTmdbId = missingTmdbId is true ? false : null,
			HasTvdbId = missingTvdbId is true ? false : null,
			IsLocked = isLocked,
			SortBy = string.IsNullOrWhiteSpace(sortBy) ? "SortName" : sortBy.Trim(),
			StartIndex = Math.Max(0, skip),
			Limit = Math.Clamp(take, 1, 200),
		}, ct));

	[McpServerTool(Name = "get_jellyfin_item", ReadOnly = true, Idempotent = true)]
	[Description("""
		Gets one item's full editable metadata: names, overview, taglines, genres, tags, studios, people (Name/Role/Type),
		dates, ratings, season/episode numbers, provider ids, locked fields, plus context (Type, Path, series/season).
		""")]
	public Task<JsonObject> GetItemAsync(
		[Description(ServerDescription)] string server,
		[Description(ItemDescription)] string itemId,
		CancellationToken ct) =>
		Run(() => this._metadata.GetItemAsync(server, itemId, ct));

	[McpServerTool(Name = "get_jellyfin_metadata_options", ReadOnly = true, Idempotent = true)]
	[Description("Lists the values Jellyfin accepts for an item: parental ratings, external-id providers (ProviderIds keys) and lockable fields.")]
	public Task<JsonObject> GetMetadataOptionsAsync(
		[Description(ServerDescription)] string server,
		[Description(ItemDescription)] string itemId,
		CancellationToken ct) =>
		Run(() => this._metadata.GetMetadataOptionsAsync(server, itemId, ct));

	[McpServerTool(Name = "update_jellyfin_item", Destructive = true, Idempotent = true)]
	[Description("""
		Changes an item's metadata on the Jellyfin server immediately. Only the fields you set are changed (null = keep);
		lists replace the whole list; ProviderIds are merged; use clearFields to empty a field. Read the item with
		get_jellyfin_item first. Returns each changed field with its old and new value, and the change-log id. To stop a later
		metadata refresh from overwriting your fix, add the field to lockedFields (or set lockData).
		""")]
	public async Task<JsonObject> UpdateItemAsync(
		[Description(ServerDescription)] string server,
		[Description(ItemDescription)] string itemId,
		[Description("The fields to change.")] JellyfinItemChanges changes,
		CancellationToken ct)
	{
		var result = await Run(() => this._metadata.UpdateItemAsync(server, itemId, changes ?? new JellyfinItemChanges(), this.Author, ct));
		return new JsonObject
		{
			["ItemId"] = result.ItemId,
			["Name"] = result.ItemName,
			["Status"] = result.Changes.Count == 0 ? "NoChanges" : "Updated",
			["ChangeLogId"] = result.ChangeLogId?.ToString(),
			["Changes"] = new JsonArray(result.Changes.Select(c => (JsonNode)new JsonObject
			{
				["Field"] = c.Field,
				["OldValue"] = c.OldValue?.DeepClone(),
				["NewValue"] = c.NewValue?.DeepClone(),
			}).ToArray()),
		};
	}

	[McpServerTool(Name = "search_jellyfin_metadata_providers", ReadOnly = true, Idempotent = true)]
	[Description("""
		Searches Jellyfin's metadata providers (TMDb, TVDB, OMDb, …) for the right match of a Movie, Series, BoxSet,
		MusicVideo, Trailer, Book, MusicAlbum, MusicArtist or Person — like Jellyfin's "Identify". Defaults to the item's own
		name and year. Returns candidates with ProviderIds to pass to apply_jellyfin_metadata_match. Not available for
		episodes or seasons: fix the series, or edit the episode with update_jellyfin_item.
		""")]
	public Task<JsonArray> SearchProvidersAsync(
		[Description(ServerDescription)] string server,
		[Description(ItemDescription)] string itemId,
		[Description("Name to search for (default: the item's name).")] string? name = null,
		[Description("Year to search for (default: the item's year).")] int? year = null,
		[Description("Known ids to look up directly, e.g. {\"Imdb\":\"tt0101272\"}.")] Dictionary<string, string>? providerIds = null,
		[Description("Only search this provider, e.g. \"TheMovieDb\".")] string? searchProviderName = null,
		CancellationToken ct = default) =>
		Run(() => this._metadata.RemoteSearchAsync(server, itemId, name, year, providerIds, searchProviderName, ct));

	[McpServerTool(Name = "apply_jellyfin_metadata_match", Destructive = true)]
	[Description("""
		Re-identifies an item as the given match (Jellyfin's "Identify"): Jellyfin replaces the item's metadata from that
		provider entry and refreshes it in the background. Pass the ProviderIds (and Name/ProductionYear) of a candidate from
		search_jellyfin_metadata_providers. Locked fields are kept. Logged in the change log.
		""")]
	public async Task<JsonObject> ApplyMatchAsync(
		[Description(ServerDescription)] string server,
		[Description(ItemDescription)] string itemId,
		[Description("The chosen candidate's ProviderIds, e.g. {\"Tmdb\":\"2907\",\"Imdb\":\"tt0101272\"}.")] Dictionary<string, string> providerIds,
		[Description("The candidate's Name.")] string? name = null,
		[Description("The candidate's ProductionYear.")] int? year = null,
		[Description("The candidate's SearchProviderName.")] string? searchProviderName = null,
		[Description("Also replace all existing images with the provider's (default false).")] bool replaceAllImages = false,
		CancellationToken ct = default)
	{
		var logId = await Run(() => this._metadata.ApplyRemoteMatchAsync(server, itemId, providerIds ?? [], name, year, searchProviderName, replaceAllImages, this.Author, ct));
		return new JsonObject
		{
			["ItemId"] = itemId,
			["Status"] = "Applied",
			["ChangeLogId"] = logId.ToString(),
			["Note"] = "Jellyfin refreshes the item in the background; call get_jellyfin_item in a few seconds to see the new metadata.",
		};
	}

	[McpServerTool(Name = "refresh_jellyfin_item", Destructive = true)]
	[Description("""
		Queues a metadata/image refresh of an item (and its children) from the providers. Modes: None, ValidationOnly,
		Default (fill in missing), FullRefresh (re-download; with replaceAllMetadata it overwrites unlocked fields — lock
		hand-fixed fields first).
		""")]
	public async Task<JsonObject> RefreshItemAsync(
		[Description(ServerDescription)] string server,
		[Description(ItemDescription)] string itemId,
		[Description("None, ValidationOnly, Default or FullRefresh.")] string metadataRefreshMode = "Default",
		[Description("None, ValidationOnly, Default or FullRefresh.")] string imageRefreshMode = "Default",
		[Description("With FullRefresh: replace all (unlocked) metadata.")] bool replaceAllMetadata = false,
		[Description("With FullRefresh: replace all images.")] bool replaceAllImages = false,
		CancellationToken ct = default)
	{
		var logId = await Run(() => this._metadata.RefreshItemAsync(server, itemId, metadataRefreshMode, imageRefreshMode, replaceAllMetadata, replaceAllImages, this.Author, ct));
		return new JsonObject { ["ItemId"] = itemId, ["Status"] = "RefreshQueued", ["ChangeLogId"] = logId.ToString() };
	}

	[McpServerTool(Name = "refresh_jellyfin_library", Destructive = false)]
	[Description("Starts a scan of all of a Jellyfin server's libraries (picks up new, moved or renamed files).")]
	public async Task<JsonObject> RefreshLibraryAsync(
		[Description(ServerDescription)] string server,
		CancellationToken ct)
	{
		var logId = await Run(() => this._metadata.RefreshLibraryAsync(server, this.Author, ct));
		return new JsonObject { ["Status"] = "ScanStarted", ["ChangeLogId"] = logId.ToString() };
	}

	[McpServerTool(Name = "add_to_jellyfin_collection", Destructive = false, Idempotent = true)]
	[Description("""
		Adds items (movies, series, …) to an existing collection. Find the collection with search_jellyfin_items
		itemTypes "BoxSet"; its members are listed by search_jellyfin_items with parentId = the collection id. Items
		already in the collection are skipped. Recorded in the change log.
		""")]
	public Task<JsonObject> AddToCollectionAsync(
		[Description(ServerDescription)] string server,
		[Description("Collection (BoxSet) id.")] string collectionId,
		[Description("Item ids to add (from search_jellyfin_items).")] string[] itemIds,
		CancellationToken ct = default) =>
		this.ChangeCollectionAsync(server, collectionId, itemIds, add: true, ct);

	[McpServerTool(Name = "create_jellyfin_collection", Destructive = false)]
	[Description("""
		Creates a new collection (BoxSet) with the given items (from search_jellyfin_items). Refused when a collection with
		that name already exists — use add_to_jellyfin_collection for that. Every item is checked first. Recorded in the
		change log.
		""")]
	public async Task<JsonObject> CreateCollectionAsync(
		[Description(ServerDescription)] string server,
		[Description("Collection name, e.g. \"Charlie Brown\".")] string name,
		[Description("Item ids to put in it (from search_jellyfin_items).")] string[] itemIds,
		CancellationToken ct = default)
	{
		var result = await Run(() => this._metadata.CreateCollectionAsync(server, name, itemIds ?? [], this.Author, ct));
		return new JsonObject
		{
			["CollectionId"] = result.CollectionId,
			["CollectionName"] = result.Name,
			["Items"] = new JsonArray(result.Items.Select(i => (JsonNode)new JsonObject { ["Id"] = i.Key, ["Name"] = i.Value }).ToArray()),
			["ChangeLogId"] = result.ChangeLogId.ToString(),
		};
	}

	[McpServerTool(Name = "remove_from_jellyfin_collection", Destructive = true, Idempotent = true)]
	[Description("""
		Removes items from a collection (the items themselves stay in the library). Confirm with the user first. Items
		not in the collection are skipped. Recorded in the change log; add_to_jellyfin_collection puts them back.
		""")]
	public Task<JsonObject> RemoveFromCollectionAsync(
		[Description(ServerDescription)] string server,
		[Description("Collection (BoxSet) id.")] string collectionId,
		[Description("Item ids to remove.")] string[] itemIds,
		CancellationToken ct = default) =>
		this.ChangeCollectionAsync(server, collectionId, itemIds, add: false, ct);

	private async Task<JsonObject> ChangeCollectionAsync(string server, string collectionId, string[] itemIds, bool add, CancellationToken ct)
	{
		var result = await Run(() => this._metadata.ChangeCollectionAsync(server, collectionId, itemIds, add, this.Author, ct));
		static JsonArray ToArray(IEnumerable<KeyValuePair<string, string?>> items) =>
			new(items.Select(i => (JsonNode)new JsonObject { ["Id"] = i.Key, ["Name"] = i.Value }).ToArray());
		return new JsonObject
		{
			["CollectionId"] = result.CollectionId,
			["CollectionName"] = result.CollectionName,
			[add ? "Added" : "Removed"] = ToArray(result.Changed),
			[add ? "AlreadyInCollection" : "NotInCollection"] = ToArray(result.Skipped),
			["ChangeLogId"] = result.ChangeLogId?.ToString(),
		};
	}

	[McpServerTool(Name = "create_jellyfin_playlist", Destructive = false)]
	[Description("""
		Creates a playlist with the given items (from search_jellyfin_items), in that order. It belongs to user (name or
		id; default: the first administrator) and is private to them unless isPublic. Recorded in the change log. Existing
		playlists: search_jellyfin_items itemTypes "Playlist".
		""")]
	public Task<JsonObject> CreatePlaylistAsync(
		[Description(ServerDescription)] string server,
		[Description("Playlist name.")] string name,
		[Description("Item ids to put in it, in order.")] string[] itemIds,
		[Description("Jellyfin user (name or id) who owns the playlist. Default: the first administrator.")] string? user = null,
		[Description("Let every user see the playlist (default false).")] bool isPublic = false,
		CancellationToken ct = default) =>
		Run(() => this._metadata.CreatePlaylistAsync(server, name, itemIds ?? [], user, isPublic, this.Author, ct));

	[McpServerTool(Name = "get_jellyfin_playlist_items", ReadOnly = true, Idempotent = true)]
	[Description("Lists a playlist's entries in order: Index, PlaylistItemId (for move_jellyfin_playlist_item), item Id, name and type.")]
	public Task<JsonObject> GetPlaylistItemsAsync(
		[Description(ServerDescription)] string server,
		[Description("Playlist id.")] string playlistId,
		CancellationToken ct = default) =>
		Run(() => this._metadata.GetPlaylistItemsAsync(server, playlistId, ct));

	[McpServerTool(Name = "add_to_jellyfin_playlist", Destructive = false)]
	[Description("""
		Appends items to the end of a playlist. Items already in it are skipped unless allowDuplicates. Recorded in the
		change log. (Removing entries is not available.)
		""")]
	public Task<JsonObject> AddToPlaylistAsync(
		[Description(ServerDescription)] string server,
		[Description("Playlist id.")] string playlistId,
		[Description("Item ids to add, in order.")] string[] itemIds,
		[Description("Add items even if they are already in the playlist (default false).")] bool allowDuplicates = false,
		CancellationToken ct = default) =>
		Run(() => this._metadata.AddToPlaylistAsync(server, playlistId, itemIds ?? [], allowDuplicates, this.Author, ct));

	[McpServerTool(Name = "move_jellyfin_playlist_item", Destructive = false, Idempotent = true)]
	[Description("Moves a playlist entry to a zero-based position (0 = first). Identify it by item Id, or by PlaylistItemId when the item is in the playlist more than once.")]
	public Task<JsonObject> MovePlaylistItemAsync(
		[Description(ServerDescription)] string server,
		[Description("Playlist id.")] string playlistId,
		[Description("The entry's item Id or PlaylistItemId (get_jellyfin_playlist_items).")] string itemId,
		[Description("New zero-based position.")] int newIndex,
		CancellationToken ct = default) =>
		Run(() => this._metadata.MovePlaylistItemAsync(server, playlistId, itemId, newIndex, this.Author, ct));

	[McpServerTool(Name = "update_jellyfin_playlist", Destructive = false, Idempotent = true)]
	[Description("Renames a playlist and/or makes it public or private. Recorded in the change log.")]
	public Task<JsonObject> UpdatePlaylistAsync(
		[Description(ServerDescription)] string server,
		[Description("Playlist id.")] string playlistId,
		[Description("New name (null = keep).")] string? name = null,
		[Description("true = every user can see it, false = only its owner and users it is shared with, null = keep.")] bool? isPublic = null,
		CancellationToken ct = default) =>
		Run(() => this._metadata.UpdatePlaylistAsync(server, playlistId, name, isPublic, this.Author, ct));

	[McpServerTool(Name = "get_jellyfin_item_images", ReadOnly = true, Idempotent = true)]
	[Description("Lists an item's (or collection's) current images: type (Primary = poster, Backdrop, Logo, Thumb, Banner, …), index, size and file.")]
	public Task<JsonObject> GetItemImagesAsync(
		[Description(ServerDescription)] string server,
		[Description("Item or collection id.")] string itemId,
		CancellationToken ct = default) =>
		Run(() => this._metadata.GetItemImagesAsync(server, itemId, ct));

	[McpServerTool(Name = "get_jellyfin_remote_images", ReadOnly = true, Idempotent = true)]
	[Description("""
		Lists images the metadata providers (TMDb, TVDB, Fanart, …) offer for an item or collection, best rated first:
		type, provider, Url (pass to set_jellyfin_image), size, language and rating. Show the user the ThumbnailUrl / Url of
		the candidates when they should choose.
		""")]
	public Task<JsonObject> GetRemoteImagesAsync(
		[Description(ServerDescription)] string server,
		[Description("Item or collection id.")] string itemId,
		[Description("Only this type: Primary (poster), Backdrop, Logo, Thumb, Banner, Art, Disc, … (default all).")] string? imageType = null,
		[Description("Only this provider, e.g. \"TheMovieDb\".")] string? providerName = null,
		[Description("Include images in every language (default false: the library's language and none).")] bool includeAllLanguages = false,
		[Description("Images to skip (paging).")] int skip = 0,
		[Description("Images to return (1-100).")] int take = 20,
		CancellationToken ct = default) =>
		Run(() => this._metadata.GetRemoteImagesAsync(server, itemId, imageType, providerName, includeAllLanguages, skip, take, ct));

	[McpServerTool(Name = "set_jellyfin_image", Destructive = true)]
	[Description("""
		Downloads an image onto a movie, series, season, episode or collection: Jellyfin fetches imageUrl (a Url from
		get_jellyfin_remote_images, or any http(s) image URL) and saves it as the item's imageType image. It replaces the
		current Primary / Logo / Thumb / … image; a Backdrop is added to the backdrops. Recorded in the change log with
		the previous image. Later refreshes keep it unless they use replaceAllImages.
		""")]
	public async Task<JsonObject> SetImageAsync(
		[Description(ServerDescription)] string server,
		[Description("Item or collection id.")] string itemId,
		[Description("Primary (poster), Backdrop, Logo, Thumb, Banner, Art, Disc, Box, BoxRear, Menu, Screenshot, Chapter or Profile.")] string imageType,
		[Description("The image's http(s) URL.")] string imageUrl,
		CancellationToken ct = default)
	{
		var logId = await Run(() => this._metadata.SetImageFromUrlAsync(server, itemId, imageType, imageUrl, this.Author, ct));
		return new JsonObject { ["ItemId"] = itemId, ["Status"] = "ImageSet", ["ChangeLogId"] = logId.ToString() };
	}

	[McpServerTool(Name = "upload_jellyfin_image", Destructive = true)]
	[Description("""
		Uploads an image file from one of this server's roots (list_roots / browse_directory) onto a movie, series,
		season, episode or collection, for an image Jellyfin cannot download itself (e.g. one made for a collection).
		The file must be a JPEG, PNG or WebP of at most 20 MB. It replaces the current Primary / Logo / Thumb / … image;
		a Backdrop is added to the backdrops. Recorded in the change log with the previous image. Prefer
		set_jellyfin_image when the image is at an http(s) URL Jellyfin can reach.
		""")]
	public async Task<JsonObject> UploadImageAsync(
		[Description(ServerDescription)] string server,
		[Description("Item or collection id.")] string itemId,
		[Description("Primary (poster), Backdrop, Logo, Thumb, Banner, Art, Disc, Box, BoxRear, Menu, Screenshot, Chapter or Profile.")] string imageType,
		[Description("Root label (from list_roots).")] string rootLabel,
		[Description("The image file's path relative to the root.")] string relativePath,
		CancellationToken ct = default)
	{
		var path = McpToolHelpers.NormalizePath(relativePath);
		var fullPath = McpToolHelpers.Guard(() => this._filesystem.ResolvePhysicalPath(rootLabel, path));
		var file = new FileInfo(fullPath);
		if (!file.Exists)
		{
			throw new McpException($"No file at {rootLabel}:{path}.");
		}

		if (file.Length > JellyfinMetadataService.MaxUploadBytes)
		{
			throw new McpException($"{rootLabel}:{path} is larger than 20 MB.");
		}

		var image = await File.ReadAllBytesAsync(fullPath, ct);
		var logId = await Run(() => this._metadata.UploadImageAsync(server, itemId, imageType, image, $"{rootLabel}:{path}", this.Author, ct));
		return new JsonObject { ["ItemId"] = itemId, ["Status"] = "ImageSet", ["ChangeLogId"] = logId.ToString() };
	}
	[McpServerTool(Name = "create_jellyfin_image_upload")]
	[Description("""
		Creates a one-time link for uploading an image file from the caller's own machine onto a movie, series, season,
		episode or collection, for an image that is neither at a URL Jellyfin can reach nor on this server's roots (e.g.
		a poster made on the caller's computer). POST the file itself as the request body to uploadUrl, e.g.
		curl -sS --fail-with-body -H "Content-Type: image/jpeg" --data-binary @poster.jpg "<uploadUrl>".
		The link needs no other credentials, works once, and expires after 10 minutes. The file must be a JPEG, PNG or
		WebP of at most 20 MB. The upload replaces the current image of that type (a Backdrop is added) and is recorded
		in the change log.
		""")]
	public JsonObject CreateImageUpload(
		[Description(ServerDescription)] string server,
		[Description("Item or collection id.")] string itemId,
		[Description("Primary (poster), Backdrop, Logo, Thumb, Banner, Art, Disc, Box, BoxRear, Menu, Screenshot, Chapter or Profile.")] string imageType)
	{
		if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(itemId))
		{
			throw new McpException("server and itemId are required.");
		}

		var type = JellyfinMetadataService.ImageTypes.FirstOrDefault(t => string.Equals(t, imageType?.Trim(), StringComparison.OrdinalIgnoreCase))
			?? throw new McpException($"imageType must be one of {string.Join(", ", JellyfinMetadataService.ImageTypes)}.");
		var token = this._uploadTokens.Create(server.Trim(), itemId.Trim(), type, this.Author);
		var path = $"/api/jellyfin/image-uploads/{token}";
		var request = this._httpContextAccessor.HttpContext?.Request;
		var scheme = request?.Headers["X-Forwarded-Proto"].FirstOrDefault() ?? request?.Scheme ?? "https";
		var host = request?.Headers["X-Forwarded-Host"].FirstOrDefault() ?? request?.Host.Value;
		return new JsonObject
		{
			["UploadUrl"] = host is null ? path : $"{scheme}://{host}{request?.PathBase}{path}",
			["UploadPath"] = path,
			["ImageType"] = type,
			["ExpiresInMinutes"] = (int)this._uploadTokens.Lifetime.TotalMinutes,
		};
	}
	[McpServerTool(Name = "get_jellyfin_change_log", ReadOnly = true, Idempotent = true)]
	[Description("""
		Lists metadata changes made through this app (newest first): who, when, which item, and for edits each field's old
		and new value — use it to review or undo a change (apply the old values with update_jellyfin_item).
		""")]
	public async Task<JsonArray> GetChangeLogAsync(
		[Description("Only this server (name or id).")] string? server = null,
		[Description("Only this item id.")] string? itemId = null,
		[Description("Entries to skip (paging).")] int skip = 0,
		[Description("Entries to return (1-200).")] int take = 50,
		CancellationToken ct = default)
	{
		Guid? serverId = null;
		if (!string.IsNullOrWhiteSpace(server))
		{
			serverId = (await Run(() => this._metadata.ResolveServerAsync(server, ct))).Id;
		}

		var changes = await this._metadata.GetChangesAsync(serverId, itemId, skip, take, ct);
		return new JsonArray(changes.Select(c => (JsonNode)new JsonObject
		{
			["Id"] = c.Id.ToString(),
			["CreatedAt"] = c.CreatedAt,
			["Server"] = c.ServerName,
			["ItemId"] = c.ItemId,
			["ItemName"] = c.ItemName,
			["ItemType"] = c.ItemType,
			["Action"] = c.Action,
			["ChangedBy"] = c.ChangedBy,
			["Via"] = c.Via,
			["Details"] = ParseDetails(c.DetailsJson),
		}).ToArray());
	}

	private static JsonNode? ParseDetails(string json)
	{
		try
		{
			return JsonNode.Parse(json);
		}
		catch (System.Text.Json.JsonException)
		{
			return json;
		}
	}

	/// <summary>Turns service errors into MCP errors the AI client can read and act on.</summary>
	private static async Task<T> Run<T>(Func<Task<T>> call)
	{
		try
		{
			return await call();
		}
		catch (JellyfinMetadataException ex)
		{
			throw new McpException(ex.Message);
		}
	}
}
