using System.ComponentModel;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Dto;
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Entities;
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Services;
using Sannel.Encoding.Manager.Web.Features.Queue.Services;

namespace Sannel.Encoding.Manager.Web.Features.Mcp.Tools;

/// <summary>
/// MCP tools for the Jellyfin pages: re-encode items from a Jellyfin server, and run the play-state and metadata syncs.
/// Server credentials (API keys, SFTP logins) are never returned.
/// </summary>
[McpServerToolType]
public class JellyfinEncodeTools
{
	private const string ServerDescription = "Jellyfin server name or id (from list_jellyfin_servers).";

	private readonly IJellyfinMetadataService _metadata;
	private readonly IJellyfinServerService _servers;
	private readonly IJellyfinEncodeService _encode;
	private readonly IJellyfinSyncService _sync;
	private readonly IJellyfinMetadataSyncService _metadataSync;
	private readonly IPresetService _presets;

	public JellyfinEncodeTools(
		IJellyfinMetadataService metadata,
		IJellyfinServerService servers,
		IJellyfinEncodeService encode,
		IJellyfinSyncService sync,
		IJellyfinMetadataSyncService metadataSync,
		IPresetService presets)
	{
		this._metadata = metadata;
		this._servers = servers;
		this._encode = encode;
		this._sync = sync;
		this._metadataSync = metadataSync;
		this._presets = presets;
	}

	[McpServerTool(Name = "list_jellyfin_destination_roots", ReadOnly = true, Idempotent = true)]
	[Description("Lists a destination Jellyfin server's upload roots (id, name, folder) for queue_jellyfin_reencode.")]
	public async Task<JsonArray> ListDestinationRootsAsync(
		[Description(ServerDescription)] string server,
		CancellationToken ct)
	{
		var resolved = await this.ResolveAsync(server, ct);
		var roots = await this._servers.GetDestinationRootsAsync(resolved.Id, ct);
		return new JsonArray(roots.Select(r => (JsonNode)new JsonObject
		{
			["Id"] = r.Id.ToString(),
			["Name"] = r.Name,
			["RootPath"] = r.RootPath,
		}).ToArray());
	}

	[McpServerTool(Name = "queue_jellyfin_reencode", Destructive = false)]
	[Description("""
		Queues Jellyfin items (movies or episodes) to be re-encoded, like the Jellyfin browse page's queue dialogs: one job
		per item. itemIds come from search_jellyfin_items (for a whole season or series, list its episodes with parentId).
		Without destinationServer the files go to the output root like any other job; with destinationServer and
		destinationRootId (list_jellyfin_destination_roots) the runner uploads them to that server, which is then
		refreshed. Returns the queued job ids and any items that could not be queued.
		""")]
	public async Task<JsonObject> QueueReencodeAsync(
		[Description("Source Jellyfin server name or id.")] string server,
		[Description("Jellyfin item ids to re-encode.")] IReadOnlyList<string> itemIds,
		[Description("Preset label (from list_presets).")] string presetLabel,
		[Description("Destination Jellyfin server name or id; leave out to encode to the output root.")] string? destinationServer = null,
		[Description("Destination root id (from list_jellyfin_destination_roots); required with destinationServer.")] Guid? destinationRootId = null,
		CancellationToken ct = default)
	{
		if (itemIds is null || itemIds.Count == 0)
		{
			throw new McpException("Give at least one item id.");
		}

		var presets = await this._presets.GetPresetsAsync(ct);
		if (!presets.Any(p => string.Equals(p.Label, presetLabel, StringComparison.Ordinal)))
		{
			throw new McpException($"Unknown preset '{presetLabel}'. Presets: {string.Join(", ", presets.Select(p => p.Label))}.");
		}

		var source = await this.ResolveAsync(server, ct);
		Guid? destServerId = null;
		if (destinationServer is not null)
		{
			var dest = await this.ResolveAsync(destinationServer, ct);
			if (!dest.IsDestination)
			{
				throw new McpException($"Jellyfin server '{dest.Name}' is not set up as a destination.");
			}

			if (destinationRootId is not { } rootId
				|| !(await this._servers.GetDestinationRootsAsync(dest.Id, ct)).Any(r => r.Id == rootId))
			{
				throw new McpException($"Give destinationRootId: one of {dest.Name}'s roots from list_jellyfin_destination_roots.");
			}

			destServerId = dest.Id;
		}
		else if (destinationRootId is not null)
		{
			throw new McpException("destinationRootId needs destinationServer.");
		}

		var queued = new JsonArray();
		var failed = new JsonArray();
		foreach (var itemId in itemIds.Distinct())
		{
			try
			{
				var job = await this._encode.QueueItemAsync(new JellyfinEncodeRequest
				{
					ServerId = source.Id,
					ItemId = itemId,
					PresetLabel = presetLabel,
					DestServerId = destServerId,
					DestRootId = destServerId is null ? null : destinationRootId,
				}, ct);
				queued.Add(new JsonObject { ["ItemId"] = itemId, ["QueueItemId"] = job.Id.ToString(), ["Name"] = job.Name });
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				failed.Add(new JsonObject { ["ItemId"] = itemId, ["Error"] = ex.Message });
			}
		}

		return new JsonObject { ["Queued"] = queued, ["Failed"] = failed };
	}

	[McpServerTool(Name = "list_jellyfin_sync_profiles", ReadOnly = true, Idempotent = true)]
	[Description("Lists the play-state sync profiles (which two servers and users they keep in step, interval, last run and its result).")]
	public async Task<JsonArray> ListSyncProfilesAsync(CancellationToken ct) =>
		new((await this._sync.GetAllSyncProfilesAsync(ct)).Select(p => (JsonNode)new JsonObject
		{
			["Id"] = p.Id.ToString(),
			["Name"] = p.Name,
			["ServerA"] = p.ServerA?.Name,
			["ServerB"] = p.ServerB?.Name,
			["IsEnabled"] = p.IsEnabled,
			["SyncIntervalMinutes"] = p.SyncIntervalMinutes,
			["LastSyncedAt"] = p.LastSyncedAt,
			["LastSyncStatus"] = p.LastSyncStatus,
		}).ToArray());

	[McpServerTool(Name = "run_jellyfin_sync", Destructive = false)]
	[Description("Runs a play-state sync profile now, like \"Sync now\" on the Jellyfin page, and waits for it. Returns its status.")]
	public async Task<JsonObject> RunSyncAsync(
		[Description("Sync profile name or id (from list_jellyfin_sync_profiles).")] string profile,
		CancellationToken ct)
	{
		var all = await this._sync.GetAllSyncProfilesAsync(ct);
		var match = (Guid.TryParse(profile, out var id)
			? all.FirstOrDefault(p => p.Id == id)
			: all.FirstOrDefault(p => string.Equals(p.Name, profile?.Trim(), StringComparison.OrdinalIgnoreCase)))
			?? throw new McpException($"No sync profile '{profile}'. Profiles: {string.Join(", ", all.Select(p => p.Name))}.");
		var loaded = await this._sync.GetSyncProfileAsync(match.Id, ct)
			?? throw new McpException($"Sync profile '{profile}' was removed.");
		await this._sync.SyncProfileAsync(loaded, ct: ct);
		var after = await this._sync.GetSyncProfileAsync(match.Id, ct);
		return new JsonObject { ["Id"] = match.Id.ToString(), ["LastSyncedAt"] = after?.LastSyncedAt, ["LastSyncStatus"] = after?.LastSyncStatus };
	}

	[McpServerTool(Name = "list_jellyfin_metadata_sync_pairs", ReadOnly = true, Idempotent = true)]
	[Description("Lists the metadata sync pairs (source server → destination server, last run and its result).")]
	public async Task<JsonArray> ListMetadataPairsAsync(CancellationToken ct) =>
		new((await this._metadataSync.GetAllPairsAsync(ct)).Select(p => (JsonNode)new JsonObject
		{
			["Id"] = p.Id.ToString(),
			["SourceServer"] = p.SourceServer?.Name,
			["DestinationServer"] = p.DestinationServer?.Name,
			["IsEnabled"] = p.IsEnabled,
			["LastSyncedAt"] = p.LastSyncedAt,
			["LastSyncStatus"] = p.LastSyncStatus,
		}).ToArray());

	[McpServerTool(Name = "run_jellyfin_metadata_sync", Destructive = true)]
	[Description("""
		Runs a metadata sync pair now, like "Sync now" on the Jellyfin page, and waits for it: metadata on the destination
		server is overwritten from the source. Returns its status. Confirm with the user first.
		""")]
	public async Task<JsonObject> RunMetadataSyncAsync(
		[Description("Metadata sync pair id (from list_jellyfin_metadata_sync_pairs).")] Guid pairId,
		CancellationToken ct)
	{
		var pair = await this._metadataSync.GetPairAsync(pairId, ct)
			?? throw new McpException($"No metadata sync pair has id {pairId}.");
		await this._metadataSync.SyncPairAsync(pair, ct: ct);
		var after = await this._metadataSync.GetPairAsync(pairId, ct);
		return new JsonObject { ["Id"] = pairId.ToString(), ["LastSyncedAt"] = after?.LastSyncedAt, ["LastSyncStatus"] = after?.LastSyncStatus };
	}

	private async Task<JellyfinServer> ResolveAsync(string server, CancellationToken ct)
	{
		try
		{
			return await this._metadata.ResolveServerAsync(server, ct);
		}
		catch (JellyfinMetadataException ex)
		{
			throw new McpException(ex.Message);
		}
	}
}
