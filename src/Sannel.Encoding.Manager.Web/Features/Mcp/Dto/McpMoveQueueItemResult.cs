namespace Sannel.Encoding.Manager.Web.Features.Mcp.Dto;

/// <summary>Result of <c>move_queue_item_to_next</c>.</summary>
public class McpMoveQueueItemResult
{
	public required Guid QueueItemId { get; init; }

	/// <summary>"Moved", or "AlreadyNext" when the item was already the next queued job.</summary>
	public required string Status { get; init; }
}
