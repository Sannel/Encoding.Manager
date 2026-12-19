using Sannel.Encoding.Manager.Web.Features.Verification.Dto;
using Sannel.Encoding.Manager.Web.Features.Verification.Entities;

namespace Sannel.Encoding.Manager.Web.Features.Verification.Services;

/// <summary>
/// The output verification queue. Runners report each file they encode; the server checks the files one at a time
/// (length, then an ffmpeg error scan), moves the good ones from the output root into the library folder of their
/// job's category (Anime, Anime Movies, Shows or Movies) on one of the library roots, and has the bad ones encoded again. Only <c>OutputVerificationWorker</c> calls the processing methods.
/// </summary>
public interface IOutputVerificationService
{
	/// <summary>
	/// Adds a file a runner just encoded to the queue (or puts it back when the track was encoded again).
	/// False when verification is off or the path is not inside the output root; the file is then left alone.
	/// </summary>
	Task<bool> RegisterOutputAsync(Guid jobId, ReportedOutput output, CancellationToken ct = default);

	/// <summary>
	/// Queues files that are already in the output root for verification, without encoding: a new verify-only job
	/// (mode "Import", status "Verifying") gets one file row per media file in the folder (or the one file), and the
	/// files are checked and moved like any encode's. Nothing is queued when verification is off, the path is outside
	/// the output root, it holds no media files, or one of its files is already waiting in the queue.
	/// </summary>
	Task<OutputImportResult> ImportAsync(OutputImportRequest request, CancellationToken ct = default);

	/// <summary>
	/// Verifies and moves the oldest pending file. False when there was nothing to do (or ffmpeg is unavailable), so
	/// the caller should wait before trying again.
	/// </summary>
	Task<bool> ProcessNextAsync(CancellationToken ct = default);

	/// <summary>
	/// Settles every "Verifying" job whose files are all done: "Finished" when all were moved, "Queued" again with
	/// only the bad tracks while retries remain, otherwise "Failed".
	/// </summary>
	Task FinalizeReadyJobsAsync(CancellationToken ct = default);

	/// <summary>Puts files left mid-check by a restart back in the queue.</summary>
	Task ResetInterruptedAsync(CancellationToken ct = default);

	/// <summary>
	/// Queues a failed job again to encode only the tracks whose files are bad or could not be moved, with a fresh
	/// retry budget. False when the job is not failed or has no such files.
	/// </summary>
	Task<bool> RequeueBadTracksAsync(Guid jobId, CancellationToken ct = default);

	/// <summary>
	/// Checks a job's rejected files again where they are, without encoding: bad files go back in the queue to be
	/// verified, files that were good but could not be moved are moved again, and the job returns to "Verifying".
	/// For a job that is failed, or queued for a re-encode no runner has started yet. False otherwise, or when the
	/// job has no such files.
	/// </summary>
	Task<bool> VerifyAgainAsync(Guid jobId, CancellationToken ct = default);

	/// <summary>
	/// Sets the job's library folder (a <c>LibraryCategory</c> value), or clears it (null / blank) so it is detected
	/// again. Verified files that were waiting for a category go back in the queue to be moved; files already moved
	/// stay where they are. False when the job does not exist or the value is not a category.
	/// </summary>
	Task<bool> SetCategoryAsync(Guid jobId, string? category, CancellationToken ct = default);

	/// <summary>
	/// Turns holding on or off for a job. While on, its verified files stay in the output root ("Held") instead of
	/// being moved into the library, and the job finishes once all of them are verified. Turning it off puts the
	/// held files back in the queue to be moved (they are not scanned again) and the job returns to "Verifying".
	/// False when the job does not exist.
	/// </summary>
	Task<bool> SetHoldAsync(Guid jobId, bool hold, CancellationToken ct = default);

	/// <summary>The files reported for a job, in track order.</summary>
	Task<IReadOnlyList<EncodeOutputFile>> GetFilesAsync(Guid jobId, CancellationToken ct = default);

	/// <summary>The files reported for several jobs, keyed by job id (jobs without files are absent).</summary>
	Task<IReadOnlyDictionary<Guid, IReadOnlyList<EncodeOutputFile>>> GetFilesAsync(IReadOnlyCollection<Guid> jobIds, CancellationToken ct = default);
}
