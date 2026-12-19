namespace Sannel.Encoding.Manager.Web.Features.Verification.Entities;

/// <summary>Values of <see cref="EncodeOutputFile.Status"/>.</summary>
public static class EncodeOutputFileStatus
{
	/// <summary>Waiting in the verification queue.</summary>
	public const string Pending = "Pending";

	/// <summary>Being checked (length, then the ffmpeg error scan).</summary>
	public const string Verifying = "Verifying";

	/// <summary>Passed both checks; waiting to be moved to the library.</summary>
	public const string Verified = "Verified";

	/// <summary>
	/// Passed both checks, but the job has no library category (it could not be detected), so the file stays in the
	/// output root until one is set.
	/// </summary>
	public const string AwaitingCategory = "AwaitingCategory";

	/// <summary>
	/// Passed both checks and kept in the output root because the job is flagged to hold its files
	/// (<c>EncodeQueueItem.HoldOutputs</c>). Moved once the flag is turned off.
	/// </summary>
	public const string Held = "Held";

	/// <summary>Verified; being copied to the library.</summary>
	public const string Copying = "Copying";

	/// <summary>Verified and moved to the destination root.</summary>
	public const string Copied = "Copied";

	/// <summary>Missing, the wrong length, or corrupt. The track is encoded again while retries remain.</summary>
	public const string Bad = "Bad";

	/// <summary>
	/// Verified, but it could not be moved to the destination root (full disk, permissions). Encoding it again would
	/// not help, so the job fails instead of being retried.
	/// </summary>
	public const string CopyFailed = "CopyFailed";
}
