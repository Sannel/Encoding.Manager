namespace Sannel.Encoding.Manager.Web.Features.Jellyfin.Dto;

/// <summary>A new collection (BoxSet): its id and name, the items it was created with (id → name) and the change-log id.</summary>
public sealed record JellyfinCollectionCreateResult(
	string CollectionId,
	string Name,
	IReadOnlyList<KeyValuePair<string, string?>> Items,
	Guid ChangeLogId);
