using System.Text.Json.Nodes;
using Sannel.Encoding.Manager.Jellyfin;
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Dto;

namespace Sannel.Encoding.Manager.Web.Features.Jellyfin.Services;

/// <summary>Playlists: create, list, add to, reorder and rename. Nothing is ever removed.</summary>
public sealed partial class JellyfinMetadataService
{
	/// <inheritdoc />
	public Task<JsonObject> CreatePlaylistAsync(string server, string name, IReadOnlyList<string> itemIds, string? user, bool isPublic, JellyfinChangeAuthor author, CancellationToken ct = default) =>
		this.CallAsync(server, async (client, resolved) =>
		{
			var trimmed = name?.Trim() ?? string.Empty;
			if (trimmed.Length == 0)
			{
				throw new JellyfinMetadataException("name is required.");
			}

			var owner = await ResolveUserAsync(client, user, ct);
			var items = await ReadItemsAsync(client, itemIds, ct);
			var request = new JsonObject
			{
				["Name"] = trimmed,
				["Ids"] = new JsonArray(items.Select(i => (JsonNode)JsonValue.Create(i.Key)!).ToArray()),
				["UserId"] = owner.Id,
				["IsPublic"] = isPublic,
			};
			var playlistId = await client.CreatePlaylistAsync(request, ct);
			var playlist = new JsonObject { ["Id"] = playlistId, ["Name"] = trimmed, ["Type"] = "Playlist" };
			var details = new JsonObject
			{
				["owner"] = owner.Name,
				["isPublic"] = isPublic,
				["items"] = ItemList(items),
			};
			var logId = await this.LogAsync(resolved, playlist, "CreatePlaylist", details, author);
			return new JsonObject
			{
				["PlaylistId"] = playlistId,
				["Name"] = trimmed,
				["Owner"] = owner.Name,
				["IsPublic"] = isPublic,
				["Items"] = ItemList(items),
				["ChangeLogId"] = logId.ToString(),
			};
		}, ct);

	/// <inheritdoc />
	public Task<JsonObject> GetPlaylistItemsAsync(string server, string playlistId, CancellationToken ct = default) =>
		this.CallAsync(server, async (client, _) =>
		{
			var (playlist, userId, userName) = await ResolvePlaylistAsync(client, playlistId, ct);
			var entries = await PlaylistEntriesAsync(client, playlist, userId, ct);
			return new JsonObject
			{
				["PlaylistId"] = playlist["Id"]?.DeepClone(),
				["Name"] = playlist["Name"]?.DeepClone(),
				["ReadAs"] = userName,
				["Count"] = entries.Count,
				["Items"] = new JsonArray(entries.Select((e, i) => (JsonNode)new JsonObject
				{
					["Index"] = i,
					["PlaylistItemId"] = e["PlaylistItemId"]?.DeepClone(),
					["Id"] = e["Id"]?.DeepClone(),
					["Name"] = e["Name"]?.DeepClone(),
					["Type"] = e["Type"]?.DeepClone(),
					["SeriesName"] = e["SeriesName"]?.DeepClone(),
					["ParentIndexNumber"] = e["ParentIndexNumber"]?.DeepClone(),
					["IndexNumber"] = e["IndexNumber"]?.DeepClone(),
					["ProductionYear"] = e["ProductionYear"]?.DeepClone(),
				}).ToArray()),
			};
		}, ct);

	/// <inheritdoc />
	public Task<JsonObject> AddToPlaylistAsync(string server, string playlistId, IReadOnlyList<string> itemIds, bool allowDuplicates, JellyfinChangeAuthor author, CancellationToken ct = default) =>
		this.CallAsync(server, async (client, resolved) =>
		{
			var (playlist, userId, _) = await ResolvePlaylistAsync(client, playlistId, ct);
			var items = await ReadItemsAsync(client, itemIds, ct);
			if (items.Count == 0)
			{
				throw new JellyfinMetadataException("Give at least one item id.");
			}

			var present = (await PlaylistEntriesAsync(client, playlist, userId, ct))
				.Select(e => e["Id"]?.GetValue<string>())
				.OfType<string>()
				.ToHashSet(StringComparer.OrdinalIgnoreCase);
			var toAdd = allowDuplicates ? items : items.Where(i => !present.Contains(i.Key)).ToList();
			var skipped = allowDuplicates ? [] : items.Where(i => present.Contains(i.Key)).ToList();
			var key = playlist["Id"]?.GetValue<string>() ?? playlistId;
			Guid? logId = null;
			if (toAdd.Count > 0)
			{
				await client.AddToPlaylistAsync(key, toAdd.Select(i => i.Key), userId, ct);
				logId = await this.LogAsync(resolved, playlist, "AddToPlaylist", new JsonObject { ["items"] = ItemList(toAdd) }, author);
			}

			return new JsonObject
			{
				["PlaylistId"] = key,
				["Name"] = playlist["Name"]?.DeepClone(),
				["Added"] = ItemList(toAdd),
				["AlreadyInPlaylist"] = ItemList(skipped),
				["ChangeLogId"] = logId?.ToString(),
			};
		}, ct);

	/// <inheritdoc />
	public Task<JsonObject> MovePlaylistItemAsync(string server, string playlistId, string entryId, int newIndex, JellyfinChangeAuthor author, CancellationToken ct = default) =>
		this.CallAsync(server, async (client, resolved) =>
		{
			var (playlist, userId, _) = await ResolvePlaylistAsync(client, playlistId, ct);
			var entries = await PlaylistEntriesAsync(client, playlist, userId, ct);
			var id = entryId?.Trim() ?? string.Empty;
			var byEntry = entries.FindIndex(e => string.Equals(e["PlaylistItemId"]?.GetValue<string>(), id, StringComparison.OrdinalIgnoreCase));
			var byItem = entries.Select((e, i) => (Entry: e, Index: i))
				.Where(x => string.Equals(x.Entry["Id"]?.GetValue<string>(), id, StringComparison.OrdinalIgnoreCase))
				.ToList();
			var from = byEntry >= 0 ? byEntry : byItem.Count == 1 ? byItem[0].Index : -1;
			if (from < 0)
			{
				throw new JellyfinMetadataException(byItem.Count > 1
					? $"{id} is in the playlist {byItem.Count} times; pass the PlaylistItemId of the one to move (get_jellyfin_playlist_items)."
					: $"{id} is not in the playlist (use an Id or PlaylistItemId from get_jellyfin_playlist_items).");
			}

			if (newIndex < 0 || newIndex >= entries.Count)
			{
				throw new JellyfinMetadataException($"newIndex must be between 0 and {entries.Count - 1}.");
			}

			var entry = entries[from];
			var playlistItemId = entry["PlaylistItemId"]?.GetValue<string>()
				?? throw new JellyfinMetadataException("Jellyfin did not return a PlaylistItemId for that entry.");
			var key = playlist["Id"]?.GetValue<string>() ?? playlistId;
			if (from != newIndex)
			{
				await client.MovePlaylistItemAsync(key, playlistItemId, newIndex, ct);
			}

			var details = new JsonObject
			{
				["item"] = new JsonObject { ["id"] = entry["Id"]?.DeepClone(), ["name"] = entry["Name"]?.DeepClone() },
				["from"] = from,
				["to"] = newIndex,
			};
			Guid? logId = from == newIndex ? null : await this.LogAsync(resolved, playlist, "MovePlaylistItem", details, author);
			return new JsonObject
			{
				["PlaylistId"] = key,
				["Item"] = entry["Name"]?.DeepClone(),
				["From"] = from,
				["To"] = newIndex,
				["ChangeLogId"] = logId?.ToString(),
			};
		}, ct);

	/// <inheritdoc />
	public Task<JsonObject> UpdatePlaylistAsync(string server, string playlistId, string? name, bool? isPublic, JellyfinChangeAuthor author, CancellationToken ct = default) =>
		this.CallAsync(server, async (client, resolved) =>
		{
			var newName = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
			if (newName is null && isPublic is null)
			{
				throw new JellyfinMetadataException("Give a new name or isPublic.");
			}

			var (playlist, _, _) = await ResolvePlaylistAsync(client, playlistId, ct);
			var key = playlist["Id"]?.GetValue<string>() ?? playlistId;
			var request = new JsonObject();
			if (newName is not null)
			{
				request["Name"] = newName;
			}

			if (isPublic is { } open)
			{
				request["IsPublic"] = open;
			}

			await client.UpdatePlaylistAsync(key, request, ct);
			var details = new JsonObject
			{
				["oldName"] = playlist["Name"]?.DeepClone(),
				["newName"] = newName,
				["isPublic"] = isPublic,
			};
			var logId = await this.LogAsync(resolved, playlist, "UpdatePlaylist", details, author);
			return new JsonObject
			{
				["PlaylistId"] = key,
				["Name"] = newName ?? playlist["Name"]?.GetValue<string>(),
				["IsPublic"] = isPublic,
				["ChangeLogId"] = logId.ToString(),
			};
		}, ct);

	/// <summary>The named user (by name or id), or the first enabled administrator when none is named.</summary>
	private static async Task<Sannel.Encoding.Manager.Jellyfin.Dto.JellyfinUser> ResolveUserAsync(IJellyfinClient client, string? user, CancellationToken ct)
	{
		var users = await client.GetUsersAsync(ct);
		if (string.IsNullOrWhiteSpace(user))
		{
			return users.FirstOrDefault(u => u.Policy is { IsAdministrator: true, IsDisabled: false })
				?? throw new JellyfinMetadataException("The Jellyfin server has no enabled administrator account to own the playlist; name a user.");
		}

		var wanted = user.Trim();
		return users.FirstOrDefault(u => string.Equals(u.Id, wanted, StringComparison.OrdinalIgnoreCase)
				|| string.Equals(u.Name, wanted, StringComparison.OrdinalIgnoreCase))
			?? throw new JellyfinMetadataException($"No Jellyfin user '{wanted}'. Users: {string.Join(", ", users.Select(u => u.Name))}.");
	}

	/// <summary>
	/// Reads a playlist as a user who can see it (playlists are private to their owner and the users they are shared
	/// with, so the administrator may not be able to): administrators first, then everyone else.
	/// </summary>
	private static async Task<(JsonObject Playlist, string UserId, string UserName)> ResolvePlaylistAsync(IJellyfinClient client, string playlistId, CancellationToken ct)
	{
		var id = playlistId?.Trim() ?? string.Empty;
		if (id.Length == 0)
		{
			throw new JellyfinMetadataException("playlistId is required.");
		}

		var users = (await client.GetUsersAsync(ct))
			.Where(u => u.Policy is not { IsDisabled: true })
			.OrderByDescending(u => u.Policy?.IsAdministrator == true);
		foreach (var user in users)
		{
			var item = await client.GetItemJsonAsync(id, user.Id, ct);
			if (item is null)
			{
				continue;
			}

			if (!string.Equals(item["Type"]?.GetValue<string>(), "Playlist", StringComparison.OrdinalIgnoreCase))
			{
				throw new JellyfinMetadataException($"{item["Name"]?.GetValue<string>() ?? id} is a {item["Type"]?.GetValue<string>() ?? "item"}, not a playlist.");
			}

			return (item, user.Id, user.Name);
		}

		throw new JellyfinMetadataException($"Playlist {id} was not found on this server.");
	}

	private static async Task<List<JsonObject>> PlaylistEntriesAsync(IJellyfinClient client, JsonObject playlist, string userId, CancellationToken ct)
	{
		var result = await client.GetPlaylistItemsJsonAsync(playlist["Id"]?.GetValue<string>() ?? string.Empty, userId, ct);
		return (result["Items"] as JsonArray ?? []).OfType<JsonObject>().ToList();
	}

	/// <summary>Reads every item (id → name), de-duplicated, so a typo changes nothing.</summary>
	private static async Task<List<KeyValuePair<string, string?>>> ReadItemsAsync(IJellyfinClient client, IReadOnlyList<string>? itemIds, CancellationToken ct)
	{
		var items = new List<KeyValuePair<string, string?>>();
		foreach (var id in (itemIds ?? []).Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => i.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
		{
			var item = await GetItemOrThrowAsync(client, id, ct);
			items.Add(new(item["Id"]?.GetValue<string>() ?? id, item["Name"]?.GetValue<string>()));
		}

		return items;
	}

	private static JsonArray ItemList(IEnumerable<KeyValuePair<string, string?>> items) =>
		new(items.Select(i => (JsonNode)new JsonObject { ["Id"] = i.Key, ["Name"] = i.Value }).ToArray());
}
