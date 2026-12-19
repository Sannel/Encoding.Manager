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

	/// <summary>
	/// "Queued", "Encoding", "CancelRequested", "Canceled", "Verifying" (encoded; the server is still checking and
	/// moving the files), "Finished" or "Failed".
	/// </summary>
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

	/// <summary>
	/// The library folder the job's verified files go to: "Anime", "AnimeMovies", "Shows" or "Movies". Null until it
	/// is detected (when the first file is ready to move) or when it could not be detected.
	/// </summary>
	public string? LibraryCategory { get; init; }

	/// <summary>
	/// True when the job keeps its verified files in the output root instead of moving them into the library
	/// (set_hold_outputs).
	/// </summary>
	public bool HoldOutputs { get; init; }

	/// <summary>How many times the job was queued again to re-encode files that failed verification.</summary>
	public int VerifyAttempt { get; init; }

	/// <summary>
	/// The encoded files the server verifies and moves into the library, with each one's state.
	/// Null when output verification is off or nothing has been encoded yet.
	/// </summary>
	public IReadOnlyList<McpOutputFileSummary>? OutputFiles { get; init; }
}
