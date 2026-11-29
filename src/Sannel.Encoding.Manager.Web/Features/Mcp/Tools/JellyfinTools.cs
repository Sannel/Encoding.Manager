using System.ComponentModel;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Sannel.Encoding.Manager.Jellyfin.Dto;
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

	public JellyfinTools(IJellyfinMetadataService metadata, IJellyfinServerService servers, McpCaller caller)
	{
		this._metadata = metadata;
		this._servers = servers;
		this._caller = caller;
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
