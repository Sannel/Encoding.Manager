namespace Sannel.Encoding.Manager.Web.Features.Mcp.Dto;

/// <summary>Result of the queue tools that act on one job (<c>requeue_bad_tracks</c>, <c>requeue_job</c>, <c>delete_queue_item</c>, …).</summary>
public class McpRequeueBadTracksResult
{
	public required Guid QueueItemId { get; init; }

	/// <summary>What happened to the job: "Queued", "Verifying", "Moved", "Updated", "CancelRequested" or "Deleted".</summary>
	public required string Status { get; init; }
}
