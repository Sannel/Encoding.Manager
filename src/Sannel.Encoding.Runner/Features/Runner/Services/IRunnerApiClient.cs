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
}
