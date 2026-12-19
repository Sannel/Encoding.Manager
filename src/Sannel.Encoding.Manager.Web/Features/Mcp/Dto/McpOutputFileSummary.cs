namespace Sannel.Encoding.Manager.Web.Features.Mcp.Dto;

/// <summary>Verification state of one encoded file of a queue item (<c>get_queue</c>).</summary>
public class McpOutputFileSummary
{
	/// <summary>Index of the track in the job's tracks.</summary>
	public required int TrackIndex { get; init; }

	/// <summary>Angle number (1-based).</summary>
	public required int Angle { get; init; }

	/// <summary>Path relative to the output root, where the runner wrote the file.</summary>
	public required string RelativePath { get; init; }

	/// <summary>Label of the library root the file was moved to; null until it is moved.</summary>
	public string? DestinationRoot { get; init; }

	/// <summary>Path of the moved file under <see cref="DestinationRoot"/>, starting with the category folder.</summary>
	public string? DestinationPath { get; init; }

	/// <summary>
	/// "Pending" (waiting to be checked), "Verifying", "Verified" (good, waiting to be moved), "AwaitingCategory"
	/// (good, but the job has no library folder: set one with set_library_category), "Held" (good, kept in the
	/// output root because the job holds its files: release with set_hold_outputs), "Copying", "Copied" (verified
	/// and moved into the library), "Bad" (wrong length or corrupt) or "CopyFailed" (good, but it could not be moved).
	/// </summary>
	public required string Status { get; init; }

	public double? ExpectedDurationSeconds { get; init; }

	public double? ActualDurationSeconds { get; init; }

	/// <summary>Why the file is bad or could not be moved.</summary>
	public string? Error { get; init; }

	/// <summary>How many times the file has been encoded.</summary>
	public required int Attempt { get; init; }
}
