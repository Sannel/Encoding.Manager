namespace Sannel.Encoding.Manager.Web.Features.Mcp.Dto;

/// <summary>One page of log entries returned by <c>get_logs</c>, newest first.</summary>
public class McpLogPage
{
	/// <summary>How many entries match the filters in total.</summary>
	public required int TotalCount { get; init; }

	public required IReadOnlyList<McpLogEntry> Entries { get; init; }
}
