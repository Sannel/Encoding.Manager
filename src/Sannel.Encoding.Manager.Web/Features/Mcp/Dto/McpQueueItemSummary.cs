namespace Sannel.Encoding.Manager.Web.Features.Mcp.Dto;

/// <summary>A queue item returned by <c>get_queue</c>.</summary>
public class McpQueueItemSummary
{
	public required Guid Id { get; init; }

	/// <summary>The job's display name, when one was set.</summary>
	public string? Name { get; init; }

	public string? RootLabel { get; init; }

	public required string DiscPath { get; init; }

	public required string Mode { get; init; }

	public required string Status { get; init; }

	public int? ProgressPercent { get; init; }

	public required int TrackCount { get; init; }

	public string? TvdbShowName { get; init; }

	/// <summary>The movie's IMDb id, when one was set.</summary>
	public string? ImdbId { get; init; }

	public required DateTimeOffset CreatedAt { get; init; }

	public string? CreatedBy { get; init; }

	public string? CreatedVia { get; init; }

	/// <summary>The runner that is encoding the job, or that last encoded it (also kept when it failed).</summary>
	public string? RunnerName { get; init; }

	public DateTimeOffset? StartedAt { get; init; }

	public DateTimeOffset? CompletedAt { get; init; }

	/// <summary>Why the last attempt failed, when the status is "Failed". get_logs with this item's id as jobId has the details.</summary>
	public string? LastError { get; init; }
}
