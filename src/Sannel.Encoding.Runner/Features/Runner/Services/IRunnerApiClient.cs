using Sannel.Encoding.Runner.Features.Runner.Dto;

namespace Sannel.Encoding.Runner.Features.Runner.Services;

/// <summary>
/// Client for communicating with the Encoding Manager web API. The server identifies the runner by its API key, so no
/// call takes a runner name.
/// </summary>
public interface IRunnerApiClient
{
	/// <summary>Who the API key belongs to (name and enabled flag).</summary>
	Task<RunnerIdentityResponse> GetIdentityAsync(CancellationToken ct = default);

	Task SendHeartbeatAsync(CancellationToken ct = default);

	Task<bool> IsEnabledAsync(CancellationToken ct = default);

	Task<ClaimedJobResponse?> ClaimNextJobAsync(CancellationToken ct = default);

	Task<bool> IsCancelRequestedAsync(Guid jobId, CancellationToken ct = default);

	Task UpdateJobStatusAsync(Guid jobId, string status, int? progressPercent = null, int? currentTrackProgressPercent = null, string? error = null, string? encodingCommand = null, CancellationToken ct = default);

	/// <summary>
	/// Tells the server a file was encoded so it can verify it and move it into the library.
	/// </summary>
	/// <param name="jobId">The job the file belongs to.</param>
	/// <param name="trackIndex">Index of the track in the job's tracks.</param>
	/// <param name="angle">Angle number (1-based).</param>
	/// <param name="relativePath">Path of the file relative to the output root, with forward slashes.</param>
	/// <param name="expectedDurationSeconds">Length the file should have; 0 when not known.</param>
	/// <param name="ct">Cancellation token.</param>
	Task ReportOutputAsync(Guid jobId, int trackIndex, int angle, string relativePath, double expectedDurationSeconds, CancellationToken ct = default);
}
