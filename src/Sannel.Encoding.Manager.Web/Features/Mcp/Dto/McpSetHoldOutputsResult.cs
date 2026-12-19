namespace Sannel.Encoding.Manager.Web.Features.Mcp.Dto;

/// <summary>Result of <c>set_hold_outputs</c>.</summary>
public class McpSetHoldOutputsResult
{
	public Guid QueueItemId { get; init; }

	/// <summary>True when the job now keeps its verified files in the output root.</summary>
	public bool HoldOutputs { get; init; }
}
