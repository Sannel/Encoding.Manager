namespace Sannel.Encoding.Manager.Web.Features.Jellyfin.Dto;

/// <summary>
/// Outcome of adding items to or removing them from a collection: the items changed (id and name), the ones that were
/// skipped (already in / not in the collection) and the change-log id.
/// </summary>
public sealed record JellyfinCollectionChangeResult(
	string CollectionId,
	string? CollectionName,
	IReadOnlyList<KeyValuePair<string, string?>> Changed,
	IReadOnlyList<KeyValuePair<string, string?>> Skipped,
	Guid? ChangeLogId);
