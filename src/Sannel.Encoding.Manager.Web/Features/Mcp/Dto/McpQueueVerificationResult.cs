namespace Sannel.Encoding.Manager.Web.Features.Mcp.Dto;

/// <summary>Result of <c>queue_verification</c>.</summary>
public class McpQueueVerificationResult
{
	/// <summary>The verify-only job (get_queue id).</summary>
	public required Guid QueueItemId { get; init; }

	/// <summary>The files queued for verification, relative to the output root.</summary>
	public required IReadOnlyList<string> Files { get; init; }
}
