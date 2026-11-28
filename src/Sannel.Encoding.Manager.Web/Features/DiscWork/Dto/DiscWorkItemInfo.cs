namespace Sannel.Encoding.Manager.Web.Features.DiscWork.Dto;

/// <summary>One running or pending item in the disc work queue.</summary>
public class DiscWorkItemInfo
{
	public required DiscWorkKind Kind { get; init; }

	/// <summary>The disc (or media folder) the item belongs to.</summary>
	public required string DiscKey { get; init; }

	public required string Description { get; init; }

	public required DateTimeOffset EnqueuedAt { get; init; }

	/// <summary>When the item started running; null while it is pending.</summary>
	public DateTimeOffset? StartedAt { get; init; }
}
