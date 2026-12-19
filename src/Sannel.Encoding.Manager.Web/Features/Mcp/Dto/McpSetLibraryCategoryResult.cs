namespace Sannel.Encoding.Manager.Web.Features.Mcp.Dto;

/// <summary>Result of <c>set_library_category</c>.</summary>
public class McpSetLibraryCategoryResult
{
	public required Guid QueueItemId { get; init; }

	/// <summary>The category now set on the job; null when it was cleared for automatic detection.</summary>
	public string? LibraryCategory { get; init; }
}
