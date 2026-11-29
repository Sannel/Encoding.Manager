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

	/// <summary>Newest first. Filters are optional.</summary>
	Task<IReadOnlyList<JellyfinMetadataChange>> GetChangesAsync(Guid? serverId, string? itemId, int skip, int take, CancellationToken ct = default);
}
