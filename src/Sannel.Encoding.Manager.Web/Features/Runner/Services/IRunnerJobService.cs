using Sannel.Encoding.Manager.Web.Features.Runner.Dto;

namespace Sannel.Encoding.Manager.Web.Features.Runner.Services;

/// <summary>
/// Service for runner job operations: heartbeats, claiming, and status updates. Runners are identified by their API key
/// (see <c>RunnerKeyAuthenticationHandler</c>); callers pass the authenticated runner, never a name from the request.
/// </summary>
public interface IRunnerJobService
{
	/// <summary>Updates the runner's LastSeenAt. Runners are created on the Runner Keys page, never here.</summary>
	Task HeartbeatAsync(Guid runnerId, CancellationToken ct = default);

	/// <summary>Returns whether the runner is enabled (false when it no longer exists).</summary>
	Task<bool> IsEnabledAsync(Guid runnerId, CancellationToken ct = default);

	/// <summary>
	/// Returns whether cancellation has been requested for the specified active runner job.
	/// </summary>
	Task<bool> IsCancelRequestedAsync(string runnerName, Guid jobId, CancellationToken ct = default);

	/// <summary>Whether a queue item belongs to the runner (used to reject updates to other runners' jobs).</summary>
	Task<JobOwnership> GetJobOwnershipAsync(Guid jobId, string runnerName, CancellationToken ct = default);

	/// <summary>
	/// Atomically claim the next "Queued" item for the given runner.
	/// Returns a populated <see cref="ClaimedJobResponse"/> or null if nothing is queued or the runner is disabled.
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
