using Sannel.Encoding.Manager.Web.Features.Runner.Dto;

namespace Sannel.Encoding.Manager.Web.Features.Runner.Services;

/// <summary>Service for runner job operations: registration, claiming, and status updates.</summary>
public interface IRunnerJobService
{
	/// <summary>Upsert a runner row and update LastSeenAt.</summary>
	Task RegisterOrUpdateRunnerAsync(string name, CancellationToken ct = default);

	/// <summary>Returns whether the named runner is enabled.</summary>
	Task<bool> IsEnabledAsync(string name, CancellationToken ct = default);

	/// <summary>
	/// Returns whether cancellation has been requested for the specified active runner job.
	/// </summary>
	Task<bool> IsCancelRequestedAsync(string runnerName, Guid jobId, CancellationToken ct = default);

	/// <summary>
	/// Atomically claim the next "Queued" item for the given runner.
	/// Returns a populated <see cref="ClaimedJobResponse"/> or null if nothing is queued.
	/// When a job is claimed, any other job still "Encoding" or "CancelRequested" on this runner is marked "Failed"
	/// (a runner works on one job at a time, so those were abandoned).
	/// </summary>
	Task<ClaimedJobResponse?> ClaimNextJobAsync(string runnerName, CancellationToken ct = default);

	/// <summary>
	/// Update job status and/or progress.
	/// For "Encoding": updates ProgressPercent only.
	/// For terminal states ("Finished"/"Failed"/"Canceled"): sets Status, CompletedAt, clears ProgressPercent.
	/// </summary>
	Task<bool> UpdateJobStatusAsync(Guid jobId, string status, int? progressPercent, int? currentTrackProgressPercent, string? error, string? encodingCommand = null, CancellationToken ct = default);
}
