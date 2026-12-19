namespace Sannel.Encoding.Manager.Web.Features.Verification.Entities;

/// <summary>
/// One file a runner encoded into the output root, waiting to be (or already) verified and moved to the verified
/// destination root. The rows with status <see cref="EncodeOutputFileStatus.Pending"/> are the verification queue:
/// the server works through them oldest first, one file at a time.
/// </summary>
public class EncodeOutputFile
{
	public Guid Id { get; set; } = Guid.NewGuid();

	/// <summary>The encode job (<c>EncodeQueueItem.Id</c>) that produced the file.</summary>
	public Guid QueueItemId { get; set; }

	/// <summary>Index of the track in the job's <c>TracksJson</c>.</summary>
	public int TrackIndex { get; set; }

	/// <summary>Angle number (1-based); 1 for titles with a single angle.</summary>
	public int Angle { get; set; } = 1;

	/// <summary>Path of the file relative to the output root (forward slashes).</summary>
	public string RelativePath { get; set; } = string.Empty;

	/// <summary>Label of the library root the file was moved to. Null until it is moved.</summary>
	public string? DestinationRootLabel { get; set; }

	/// <summary>Path of the moved file relative to <see cref="DestinationRootLabel"/>, starting with the category folder.</summary>
	public string? DestinationRelativePath { get; set; }

	/// <summary>Length the file should have, in seconds (from the runner's scan of the source).</summary>
	public double ExpectedDurationSeconds { get; set; }

	/// <summary>Length ffmpeg read from the file, in seconds. Null until checked or when it could not be read.</summary>
	public double? ActualDurationSeconds { get; set; }

	/// <summary>One of the <see cref="EncodeOutputFileStatus"/> values.</summary>
	public string Status { get; set; } = EncodeOutputFileStatus.Pending;

	/// <summary>Why the file is bad. Null otherwise.</summary>
	public string? Error { get; set; }

	/// <summary>How many times this file has been encoded and reported (1 for the first encode).</summary>
	public int Attempt { get; set; } = 1;

	/// <summary>When the runner (last) reported the file; the queue is ordered by this.</summary>
	public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

	/// <summary>When the file was moved or found bad.</summary>
	public DateTimeOffset? CompletedAt { get; set; }
}
