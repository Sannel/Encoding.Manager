namespace Sannel.Encoding.Manager.Web.Features.Jellyfin.Dto;

/// <summary>Outcome of a metadata edit: the fields that changed (empty when nothing differed) and the change-log id.</summary>
public sealed record JellyfinItemUpdateResult(string ItemId, string? ItemName, IReadOnlyList<JellyfinFieldChange> Changes, Guid? ChangeLogId);
