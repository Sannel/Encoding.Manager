using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Sannel.Encoding.Manager.Jellyfin;
using Sannel.Encoding.Manager.Jellyfin.Dto;
using Sannel.Encoding.Manager.Web.Features.Data;
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Dto;
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Entities;

namespace Sannel.Encoding.Manager.Web.Features.Jellyfin.Services;

/// <inheritdoc />
public sealed partial class JellyfinMetadataService : IJellyfinMetadataService
{
	/// <summary>Item types Jellyfin can search the metadata providers for (POST /Items/RemoteSearch/{type}).</summary>
	internal static readonly IReadOnlyList<string> RemoteSearchTypes =
		["Movie", "Series", "BoxSet", "MusicVideo", "Trailer", "Book", "MusicAlbum", "MusicArtist", "Person"];

	internal static readonly IReadOnlyList<string> RefreshModes = ["None", "ValidationOnly", "Default", "FullRefresh"];

	private const string SearchFields = "ProviderIds,Path,Overview,Genres,ProductionYear,PremiereDate,DateCreated";

	private readonly IDbContextFactory<AppDbContext> _dbFactory;
	private readonly JellyfinServerService _servers;
	private readonly IJellyfinClientFactory _clientFactory;
	private readonly ILogger<JellyfinMetadataService> _logger;

	public JellyfinMetadataService(
		IDbContextFactory<AppDbContext> dbFactory,
		JellyfinServerService servers,
		IJellyfinClientFactory clientFactory,
		ILogger<JellyfinMetadataService> logger)
	{
		this._dbFactory = dbFactory;
		this._servers = servers;
		this._clientFactory = clientFactory;
		this._logger = logger;
	}

	/// <inheritdoc />
	public async Task<JellyfinServer> ResolveServerAsync(string server, CancellationToken ct = default)
	{
		var all = await this._servers.GetAllServersAsync(ct);
		var match = Guid.TryParse(server, out var id)
			? all.FirstOrDefault(s => s.Id == id)
			: all.FirstOrDefault(s => string.Equals(s.Name, server?.Trim(), StringComparison.OrdinalIgnoreCase));
		return match ?? throw new JellyfinMetadataException(all.Count == 0
			? "No Jellyfin servers are configured."
			: $"No Jellyfin server '{server}'. Configured servers: {string.Join(", ", all.Select(s => $"{s.Name} ({s.Id})"))}.");
	}

	/// <inheritdoc />
	public Task<JsonArray> GetLibrariesAsync(string server, CancellationToken ct = default) =>
		this.CallAsync(server, async (client, _) =>
		{
			var folders = await client.GetVirtualFoldersAsync(ct);
			return new JsonArray(folders.Select(f => (JsonNode)new JsonObject
			{
				["Id"] = f.ItemId,
				["Name"] = f.Name,
				["CollectionType"] = f.CollectionType,
				["Locations"] = new JsonArray(f.Locations.Select(l => (JsonNode)JsonValue.Create(l)!).ToArray()),
			}).ToArray());
		}, ct);

	/// <inheritdoc />
	public Task<JsonObject> SearchItemsAsync(string server, GetItemsRequest request, CancellationToken ct = default) =>
		this.CallAsync(server, async (client, _) =>
		{
			request.Fields = SearchFields;
			var result = await client.GetItemsJsonAsync(request, ct);
			var items = (result["Items"] as JsonArray ?? []).OfType<JsonObject>().Select(i => (JsonNode)Summary(i)).ToArray();
			return new JsonObject
			{
				["TotalRecordCount"] = result["TotalRecordCount"]?.DeepClone(),
				["StartIndex"] = request.StartIndex ?? 0,
				["Items"] = new JsonArray(items),
			};
		}, ct);

	/// <inheritdoc />
	public Task<JsonObject> GetItemAsync(string server, string itemId, CancellationToken ct = default) =>
		this.CallAsync(server, async (client, _) => JellyfinItemEditor.ToView(await GetItemOrThrowAsync(client, itemId, ct)), ct);

	/// <inheritdoc />
	public Task<JsonObject> GetMetadataOptionsAsync(string server, string itemId, CancellationToken ct = default) =>
		this.CallAsync(server, async (client, _) =>
		{
			var info = await client.GetMetadataEditorInfoAsync(itemId, ct)
				?? throw new JellyfinMetadataException($"Item {itemId} was not found.");
			return new JsonObject
			{
				["ParentalRatings"] = new JsonArray((info["ParentalRatingOptions"] as JsonArray ?? [])
					.Select(r => r?["Name"]?.DeepClone()).Where(n => n is not null).ToArray()),
				["ExternalIdProviders"] = new JsonArray((info["ExternalIdInfos"] as JsonArray ?? []).OfType<JsonObject>()
					.Select(e => (JsonNode)new JsonObject { ["Key"] = e["Key"]?.DeepClone(), ["Name"] = e["Name"]?.DeepClone(), ["Type"] = e["Type"]?.DeepClone() })
					.ToArray()),
				["ContentType"] = info["ContentType"]?.DeepClone(),
				["LockableFields"] = new JsonArray(JellyfinItemEditor.LockableFields.Select(f => (JsonNode)JsonValue.Create(f)!).ToArray()),
			};
		}, ct);

	/// <inheritdoc />
	public Task<JellyfinItemUpdateResult> UpdateItemAsync(string server, string itemId, JellyfinItemChanges changes, JellyfinChangeAuthor author, CancellationToken ct = default) =>
		this.CallAsync(server, async (client, resolved) =>
		{
			var item = await GetItemOrThrowAsync(client, itemId, ct);
			var (changed, errors) = JellyfinItemEditor.Apply(item, changes);
			if (errors.Count > 0)
			{
				throw new JellyfinMetadataException("Nothing was changed:\n- " + string.Join("\n- ", errors));
			}

			var name = item["Name"]?.GetValue<string>();
			if (changed.Count == 0)
			{
				return new JellyfinItemUpdateResult(itemId, name, [], null);
			}

			await client.UpdateItemJsonAsync(itemId, item, ct);
			var details = new JsonArray(changed.Select(c => (JsonNode)new JsonObject
			{
				["field"] = c.Field,
				["oldValue"] = c.OldValue?.DeepClone(),
				["newValue"] = c.NewValue?.DeepClone(),
			}).ToArray());
			var logId = await this.LogAsync(resolved, item, "Update", details, author);
			return new JellyfinItemUpdateResult(itemId, name, changed, logId);
		}, ct);

	/// <inheritdoc />
	public Task<JsonArray> RemoteSearchAsync(string server, string itemId, string? name, int? year, IReadOnlyDictionary<string, string>? providerIds, string? searchProviderName, CancellationToken ct = default) =>
		this.CallAsync(server, async (client, _) =>
		{
			var item = await GetItemOrThrowAsync(client, itemId, ct);
			var type = RemoteSearchType(item);
			var searchInfo = new JsonObject
			{
				["Name"] = string.IsNullOrWhiteSpace(name) ? item["Name"]?.DeepClone() : name.Trim(),
				["Year"] = year is { } y ? y : item["ProductionYear"]?.DeepClone(),
				["ProviderIds"] = providerIds is { Count: > 0 }
					? new JsonObject(providerIds.Select(p => new KeyValuePair<string, JsonNode?>(p.Key, p.Value)))
					: new JsonObject(),
			};
			var query = new JsonObject
			{
				["SearchInfo"] = searchInfo,
				["ItemId"] = itemId,
				["SearchProviderName"] = string.IsNullOrWhiteSpace(searchProviderName) ? null : searchProviderName.Trim(),
				["IncludeDisabledProviders"] = false,
			};
			var results = await client.RemoteSearchAsync(type, query, ct);
			return new JsonArray(results.OfType<JsonObject>().Select(r => (JsonNode)new JsonObject
			{
				["Name"] = r["Name"]?.DeepClone(),
				["ProductionYear"] = r["ProductionYear"]?.DeepClone(),
				["PremiereDate"] = r["PremiereDate"]?.DeepClone(),
				["ProviderIds"] = r["ProviderIds"]?.DeepClone(),
				["SearchProviderName"] = r["SearchProviderName"]?.DeepClone(),
				["Overview"] = Shorten(r["Overview"]?.GetValue<string>(), 400),
				["ImageUrl"] = r["ImageUrl"]?.DeepClone(),
			}).ToArray());
		}, ct);

	/// <inheritdoc />
	public Task<Guid> ApplyRemoteMatchAsync(string server, string itemId, IReadOnlyDictionary<string, string> providerIds, string? name, int? year, string? searchProviderName, bool replaceAllImages, JellyfinChangeAuthor author, CancellationToken ct = default) =>
		this.CallAsync(server, async (client, resolved) =>
		{
			if (providerIds.Count == 0 || providerIds.All(p => string.IsNullOrWhiteSpace(p.Value)))
			{
				throw new JellyfinMetadataException("providerIds is required (e.g. {\"Tmdb\":\"2907\"} from search_jellyfin_metadata_providers).");
			}

			var item = await GetItemOrThrowAsync(client, itemId, ct);
			RemoteSearchType(item);
			var ids = new JsonObject(providerIds
				.Where(p => !string.IsNullOrWhiteSpace(p.Value))
				.Select(p => new KeyValuePair<string, JsonNode?>(p.Key.Trim(), p.Value.Trim())));
			var result = new JsonObject
			{
				["Name"] = string.IsNullOrWhiteSpace(name) ? item["Name"]?.DeepClone() : name.Trim(),
				["ProductionYear"] = year,
				["ProviderIds"] = ids,
				["SearchProviderName"] = string.IsNullOrWhiteSpace(searchProviderName) ? null : searchProviderName.Trim(),
				["Artists"] = new JsonArray(),
			};
			await client.ApplyRemoteSearchResultAsync(itemId, result, replaceAllImages, ct);
			var details = new JsonObject
			{
				["previousProviderIds"] = item["ProviderIds"]?.DeepClone(),
				["match"] = result.DeepClone(),
				["replaceAllImages"] = replaceAllImages,
			};
			return await this.LogAsync(resolved, item, "ApplyRemoteMatch", details, author);
		}, ct);

	/// <inheritdoc />
	public Task<Guid> RefreshItemAsync(string server, string itemId, string metadataRefreshMode, string imageRefreshMode, bool replaceAllMetadata, bool replaceAllImages, JellyfinChangeAuthor author, CancellationToken ct = default) =>
		this.CallAsync(server, async (client, resolved) =>
		{
			var metadataMode = RefreshMode(metadataRefreshMode, nameof(metadataRefreshMode));
			var imageMode = RefreshMode(imageRefreshMode, nameof(imageRefreshMode));
			var item = await GetItemOrThrowAsync(client, itemId, ct);
			await client.RefreshItemAsync(itemId, metadataMode, imageMode, replaceAllMetadata, replaceAllImages, ct);
			var details = new JsonObject
			{
				["metadataRefreshMode"] = metadataMode,
				["imageRefreshMode"] = imageMode,
				["replaceAllMetadata"] = replaceAllMetadata,
				["replaceAllImages"] = replaceAllImages,
			};
			return await this.LogAsync(resolved, item, "Refresh", details, author);
		}, ct);

	/// <inheritdoc />
	public Task<Guid> RefreshLibraryAsync(string server, JellyfinChangeAuthor author, CancellationToken ct = default) =>
		this.CallAsync(server, async (client, resolved) =>
		{
			await client.RefreshLibraryAsync(ct);
			return await this.LogAsync(resolved, null, "RefreshLibrary", new JsonObject(), author);
		}, ct);

	/// <inheritdoc />
	public Task<JellyfinCollectionChangeResult> ChangeCollectionAsync(string server, string collectionId, IReadOnlyList<string> itemIds, bool add, JellyfinChangeAuthor author, CancellationToken ct = default) =>
		this.CallAsync(server, async (client, resolved) =>
		{
			var ids = itemIds.Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => i.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
			if (ids.Count == 0)
			{
				throw new JellyfinMetadataException("Give at least one item id.");
			}

			var collection = await GetItemOrThrowAsync(client, collectionId, ct);
			if (!string.Equals(collection["Type"]?.GetValue<string>(), "BoxSet", StringComparison.OrdinalIgnoreCase))
			{
				throw new JellyfinMetadataException($"{collection["Name"]?.GetValue<string>() ?? collectionId} is not a collection (BoxSet).");
			}

			// Read every item first so a typo changes nothing.
			var items = new List<KeyValuePair<string, string?>>();
			foreach (var id in ids)
			{
				var item = await GetItemOrThrowAsync(client, id, ct);
				items.Add(new(item["Id"]?.GetValue<string>() ?? id, item["Name"]?.GetValue<string>()));
			}

			// A collection's members are linked children: Jellyfin returns them only for a recursive query (a non-recursive one is empty).
			var members = await client.GetItemsJsonAsync(new GetItemsRequest { ParentId = collection["Id"]?.GetValue<string>() ?? collectionId, Recursive = true, Fields = "Path" }, ct);
			var memberIds = (members["Items"] as JsonArray ?? []).OfType<JsonObject>()
				.Select(m => m["Id"]?.GetValue<string>())
				.OfType<string>()
				.ToHashSet(StringComparer.OrdinalIgnoreCase);

			var toChange = items.Where(i => memberIds.Contains(i.Key) != add).ToList();
			var skipped = items.Where(i => memberIds.Contains(i.Key) == add).ToList();
			var collectionKey = collection["Id"]?.GetValue<string>() ?? collectionId;
			if (toChange.Count == 0)
			{
				return new JellyfinCollectionChangeResult(collectionKey, collection["Name"]?.GetValue<string>(), [], skipped, null);
			}

			if (add)
			{
				await client.AddToCollectionAsync(collectionKey, toChange.Select(i => i.Key), ct);
			}
			else
			{
				await client.RemoveFromCollectionAsync(collectionKey, toChange.Select(i => i.Key), ct);
			}

			var details = new JsonObject
			{
				["items"] = new JsonArray(toChange.Select(i => (JsonNode)new JsonObject { ["id"] = i.Key, ["name"] = i.Value }).ToArray()),
			};
			var logId = await this.LogAsync(resolved, collection, add ? "AddToCollection" : "RemoveFromCollection", details, author);
			return new JellyfinCollectionChangeResult(collectionKey, collection["Name"]?.GetValue<string>(), toChange, skipped, logId);
		}, ct);

	/// <inheritdoc />
	public Task<JellyfinCollectionCreateResult> CreateCollectionAsync(string server, string name, IReadOnlyList<string> itemIds, JellyfinChangeAuthor author, CancellationToken ct = default) =>
		this.CallAsync(server, async (client, resolved) =>
		{
			var trimmed = name?.Trim() ?? string.Empty;
			if (trimmed.Length == 0)
			{
				throw new JellyfinMetadataException("name is required.");
			}

			var existing = await client.GetItemsJsonAsync(new GetItemsRequest { Recursive = true, IncludeItemTypes = "BoxSet", Fields = "Path" }, ct);
			var duplicate = (existing["Items"] as JsonArray ?? []).OfType<JsonObject>()
				.FirstOrDefault(b => string.Equals(b["Name"]?.GetValue<string>(), trimmed, StringComparison.OrdinalIgnoreCase));
			if (duplicate is not null)
			{
				throw new JellyfinMetadataException($"A collection named '{duplicate["Name"]}' already exists (id {duplicate["Id"]}); add items to it with add_to_jellyfin_collection.");
			}

			var items = await ReadItemsAsync(client, itemIds, ct);
			var collectionId = await client.CreateCollectionAsync(trimmed, items.Select(i => i.Key), ct);
			var collection = new JsonObject { ["Id"] = collectionId, ["Name"] = trimmed, ["Type"] = "BoxSet" };
			var details = new JsonObject
			{
				["items"] = new JsonArray(items.Select(i => (JsonNode)new JsonObject { ["id"] = i.Key, ["name"] = i.Value }).ToArray()),
			};
			var logId = await this.LogAsync(resolved, collection, "CreateCollection", details, author);
			return new JellyfinCollectionCreateResult(collectionId, trimmed, items, logId);
		}, ct);

	/// <inheritdoc />
	public async Task<IReadOnlyList<JellyfinMetadataChange>> GetChangesAsync(Guid? serverId, string? itemId, int skip, int take, CancellationToken ct = default)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct);
		var query = ctx.JellyfinMetadataChanges.AsNoTracking();
		if (serverId is { } sid)
		{
			query = query.Where(c => c.ServerId == sid);
		}

		if (!string.IsNullOrWhiteSpace(itemId))
		{
			query = query.Where(c => c.ItemId == itemId);
		}

		// CreatedAt is always UTC, so it sorts correctly both as SQLite's ISO-8601 text and as Postgres timestamptz.
		return await query
			.OrderByDescending(c => c.CreatedAt)
			.Skip(Math.Max(0, skip))
			.Take(Math.Clamp(take, 1, 200))
			.ToListAsync(ct);
	}

	/// <summary>Summary row for search results: enough to pick the right item and spot missing metadata.</summary>
	internal static JsonObject Summary(JsonObject item) => new()
	{
		["Id"] = item["Id"]?.DeepClone(),
		["Name"] = item["Name"]?.DeepClone(),
		["Type"] = item["Type"]?.DeepClone(),
		["ProductionYear"] = item["ProductionYear"]?.DeepClone(),
		["SeriesName"] = item["SeriesName"]?.DeepClone(),
		["ParentIndexNumber"] = item["ParentIndexNumber"]?.DeepClone(),
		["IndexNumber"] = item["IndexNumber"]?.DeepClone(),
		["Path"] = item["Path"]?.DeepClone(),
		["ProviderIds"] = item["ProviderIds"]?.DeepClone(),
		["Genres"] = item["Genres"]?.DeepClone(),
		["HasOverview"] = !string.IsNullOrWhiteSpace(item["Overview"]?.GetValue<string>()),
		["IsFolder"] = item["IsFolder"]?.DeepClone(),
	};

	internal static string RemoteSearchType(JsonObject item)
	{
		var type = item["Type"]?.GetValue<string>();
		return RemoteSearchTypes.FirstOrDefault(t => string.Equals(t, type, StringComparison.OrdinalIgnoreCase))
			?? throw new JellyfinMetadataException(
				$"Jellyfin can't search metadata providers for a {type ?? "item"}; only {string.Join(", ", RemoteSearchTypes)}. " +
				"For episodes and seasons, fix the series (or edit the episode's fields and provider ids directly), then refresh.");
	}

	private static string RefreshMode(string value, string name) =>
		RefreshModes.FirstOrDefault(m => string.Equals(m, value?.Trim(), StringComparison.OrdinalIgnoreCase))
			?? throw new JellyfinMetadataException($"{name} must be one of {string.Join(", ", RefreshModes)}.");

	private static string? Shorten(string? text, int max) =>
		text is null || text.Length <= max ? text : string.Concat(text.AsSpan(0, max - 1), "…");

	private static async Task<JsonObject> GetItemOrThrowAsync(IJellyfinClient client, string itemId, CancellationToken ct)
	{
		if (string.IsNullOrWhiteSpace(itemId))
		{
			throw new JellyfinMetadataException("itemId is required.");
		}

		return await client.GetItemJsonAsync(itemId.Trim(), await AdminUserIdAsync(client, ct), ct)
			?? throw new JellyfinMetadataException($"Item {itemId} was not found on this server.");
	}

	/// <summary>
	/// Jellyfin only returns a single item to an API key on behalf of a user; read it as an enabled administrator,
	/// who can see every library (this is what Jellyfin's own metadata editor does).
	/// </summary>
	private static async Task<string> AdminUserIdAsync(IJellyfinClient client, CancellationToken ct)
	{
		var users = await client.GetUsersAsync(ct);
		return users.FirstOrDefault(u => u.Policy is { IsAdministrator: true, IsDisabled: false })?.Id
			?? throw new JellyfinMetadataException("The Jellyfin server has no enabled administrator account to read items as.");
	}

	/// <summary>Resolves the server, creates its client and turns Jellyfin/HTTP failures into readable errors.</summary>
	private async Task<T> CallAsync<T>(string server, Func<IJellyfinClient, JellyfinServer, Task<T>> call, CancellationToken ct)
	{
		var resolved = await this.ResolveServerAsync(server, ct);
		IJellyfinClient client;
		try
		{
			client = this._clientFactory.CreateClient(resolved.BaseUrl, this._servers.DecryptApiKey(resolved.ApiKey));
		}
		catch (JellyfinCredentialException ex)
		{
			throw new JellyfinMetadataException($"{resolved.Name}: {ex.Message}", ex);
		}

		try
		{
			return await call(client, resolved);
		}
		catch (HttpRequestException ex)
		{
			LogCallFailed(this._logger, ex, resolved.Name);
			throw new JellyfinMetadataException($"{resolved.Name}: {ex.Message}", ex);
		}
		catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
		{
			throw new JellyfinMetadataException($"{resolved.Name}: the Jellyfin server did not answer in time.", ex);
		}
	}

	private async Task<Guid> LogAsync(JellyfinServer server, JsonObject? item, string action, JsonNode details, JellyfinChangeAuthor author)
	{
		var entry = new JellyfinMetadataChange
		{
			ServerId = server.Id,
			ServerName = server.Name,
			ItemId = item?["Id"]?.GetValue<string>(),
			ItemName = item?["Name"]?.GetValue<string>(),
			ItemType = item?["Type"]?.GetValue<string>(),
			Action = action,
			DetailsJson = details.ToJsonString(new JsonSerializerOptions { WriteIndented = false }),
			ChangedBy = author.DisplayName,
			ChangedByObjectId = author.ObjectId,
			Via = author.Via,
		};

		await using var ctx = await this._dbFactory.CreateDbContextAsync(CancellationToken.None);
		ctx.JellyfinMetadataChanges.Add(entry);

		// The change already happened on the Jellyfin server; record it even if the caller has gone away.
		await ctx.SaveChangesAsync(CancellationToken.None);
		LogChanged(this._logger, action, entry.ItemName ?? "(library)", server.Name, author.DisplayName ?? "unknown", author.Via);
		return entry.Id;
	}

	[LoggerMessage(Level = LogLevel.Information, Message = "Jellyfin metadata {Action} on {Item} ({Server}) by {User} via {Via}")]
	private static partial void LogChanged(ILogger logger, string action, string item, string server, string user, string via);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Jellyfin call to {Server} failed")]
	private static partial void LogCallFailed(ILogger logger, Exception exception, string server);
}
