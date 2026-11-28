namespace Sannel.Encoding.Manager.Web.Features.DiscWork.Dto;

/// <summary>Point-in-time view of the disc work queue.</summary>
public class DiscWorkQueueSnapshot
{
	/// <summary>The disc currently being worked on, or null when the queue is idle.</summary>
	public string? ActiveDisc { get; init; }

	/// <summary>The item running now, or null.</summary>
	public DiscWorkItemInfo? Running { get; init; }

	/// <summary>Pending items in the order they will run (the active disc's items first, then each waiting disc's).</summary>
	public required IReadOnlyList<DiscWorkItemInfo> Pending { get; init; }
}
