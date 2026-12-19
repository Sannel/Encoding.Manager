using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sannel.Encoding.Manager.Web.Features.Runner.Authentication;
using Sannel.Encoding.Manager.Web.Features.Runner.Dto;
using Sannel.Encoding.Manager.Web.Features.Runner.Services;
using Sannel.Encoding.Manager.Web.Features.Verification.Dto;
using Sannel.Encoding.Manager.Web.Features.Verification.Services;

namespace Sannel.Encoding.Manager.Web.Features.Runner.Controllers;

/// <summary>
/// API controller for encoding runner operations. The caller is identified by its runner API key; no endpoint takes a
/// runner name, and a runner can only see and update its own jobs.
/// </summary>
[ApiController]
[Route("api/runner")]
[Authorize(Policy = RunnerKeyDefaults.Policy)]
public class RunnerController : ControllerBase
{
	private readonly IRunnerJobService _runnerJobService;
	private readonly IOutputVerificationService _verification;
	private readonly ILogger<RunnerController> _logger;

	public RunnerController(IRunnerJobService runnerJobService, IOutputVerificationService verification, ILogger<RunnerController> logger)
	{
		this._runnerJobService = runnerJobService;
		this._verification = verification;
		this._logger = logger;
	}

	/// <summary>The authenticated runner (the RunnerApi policy guarantees the claims are present).</summary>
	private AuthenticatedRunner CurrentRunner =>
		AuthenticatedRunner.FromPrincipal(this.User)
		?? throw new InvalidOperationException("The request was not authenticated as a runner.");

	/// <summary>Returns the runner the key belongs to. Runners call this at startup to learn their name.</summary>
	[HttpGet("me")]
	[ProducesResponseType(typeof(RunnerIdentityResponse), StatusCodes.Status200OK)]
	public async Task<ActionResult<RunnerIdentityResponse>> GetMe(CancellationToken ct)
	{
		var runner = this.CurrentRunner;
		var isEnabled = await this._runnerJobService.IsEnabledAsync(runner.RunnerId, ct);
		return this.Ok(new RunnerIdentityResponse { Name = runner.Name, IsEnabled = isEnabled });
	}

	/// <summary>Runner heartbeat — updates LastSeenAt.</summary>
	[HttpPost("heartbeat")]
	[ProducesResponseType(StatusCodes.Status200OK)]
	public async Task<IActionResult> Heartbeat(CancellationToken ct)
	{
		await this._runnerJobService.HeartbeatAsync(this.CurrentRunner.RunnerId, ct);
		return this.Ok();
	}

	/// <summary>Whether the runner is enabled.</summary>
	[HttpGet("enabled")]
	[ProducesResponseType(typeof(RunnerStatusResponse), StatusCodes.Status200OK)]
	public async Task<ActionResult<RunnerStatusResponse>> GetEnabled(CancellationToken ct)
	{
		var isEnabled = await this._runnerJobService.IsEnabledAsync(this.CurrentRunner.RunnerId, ct);
		return this.Ok(new RunnerStatusResponse { IsEnabled = isEnabled });
	}

	/// <summary>Whether cancel was requested for one of the runner's jobs.</summary>
	[HttpGet("jobs/{jobId:guid}/cancel-requested")]
	[ProducesResponseType(typeof(CancelRequestResponse), StatusCodes.Status200OK)]
	[ProducesResponseType(StatusCodes.Status403Forbidden)]
	public async Task<ActionResult<CancelRequestResponse>> GetCancelRequested(Guid jobId, CancellationToken ct)
	{
		var runner = this.CurrentRunner;
		if (await this.IsOtherRunnersJobAsync(jobId, runner, ct))
		{
			return this.Forbid();
		}

		var cancelRequested = await this._runnerJobService.IsCancelRequestedAsync(runner.Name, jobId, ct);
		return this.Ok(new CancelRequestResponse { CancelRequested = cancelRequested });
	}

	/// <summary>
	/// Atomically claims the next queued job for the runner. Returns 204 if nothing is available or the runner is
	/// disabled.
	/// </summary>
	[HttpPost("claim-next")]
	[ProducesResponseType(typeof(ClaimedJobResponse), StatusCodes.Status200OK)]
	[ProducesResponseType(StatusCodes.Status204NoContent)]
	public async Task<IActionResult> ClaimNext(CancellationToken ct)
	{
		var job = await this._runnerJobService.ClaimNextJobAsync(this.CurrentRunner.Name, ct);
		return job is null ? this.NoContent() : this.Ok(job);
	}

	/// <summary>Updates the status and/or progress of one of the runner's jobs.</summary>
	[HttpPut("items/{id:guid}/status")]
	[ProducesResponseType(StatusCodes.Status200OK)]
	[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
	[ProducesResponseType(StatusCodes.Status403Forbidden)]
	public async Task<IActionResult> UpdateStatus(Guid id, [FromBody] UpdateStatusRequest request, CancellationToken ct)
	{
		if (string.IsNullOrWhiteSpace(request.Status))
		{
			return this.BadRequest(new ProblemDetails
			{
				Status = StatusCodes.Status400BadRequest,
				Title = "Invalid request",
				Detail = "Status is required."
			});
		}

		var runner = this.CurrentRunner;
		if (await this.IsOtherRunnersJobAsync(id, runner, ct))
		{
			return this.Forbid();
		}

		// A missing item was deleted while the runner worked on it; the runner's cancel-requested poll stops it, so
		// its remaining status reports are accepted and ignored rather than failing the runner.
		await this._runnerJobService.UpdateJobStatusAsync(id, request.Status, request.ProgressPercent, request.CurrentTrackProgressPercent, request.Error, request.EncodingCommand, ct);
		return this.Ok();
	}

	/// <summary>
	/// Reports a file the runner finished encoding, so the server can verify it and move it to the verified
	/// destination root. Accepted and ignored when verification is off.
	/// </summary>
	[HttpPost("items/{id:guid}/outputs")]
	[ProducesResponseType(StatusCodes.Status200OK)]
	[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
	[ProducesResponseType(StatusCodes.Status403Forbidden)]
	public async Task<IActionResult> ReportOutput(Guid id, [FromBody] ReportOutputRequest request, CancellationToken ct)
	{
		if (string.IsNullOrWhiteSpace(request.RelativePath) || request.TrackIndex < 0)
		{
			return this.BadRequest(new ProblemDetails
			{
				Status = StatusCodes.Status400BadRequest,
				Title = "Invalid request",
				Detail = "RelativePath and a non-negative TrackIndex are required."
			});
		}

		var runner = this.CurrentRunner;
		if (await this._runnerJobService.GetJobOwnershipAsync(id, runner.Name, ct) != JobOwnership.Owned)
		{
			this._logger.LogWarning("Runner {RunnerName} reported an output for job {JobId}, which is not its job.", runner.Name, id);
			return this.Forbid();
		}

		await this._verification.RegisterOutputAsync(
			id,
			new ReportedOutput(request.TrackIndex, request.Angle, request.RelativePath, request.ExpectedDurationSeconds),
			ct);
		return this.Ok();
	}

	private async Task<bool> IsOtherRunnersJobAsync(Guid jobId, AuthenticatedRunner runner, CancellationToken ct)
	{
		if (await this._runnerJobService.GetJobOwnershipAsync(jobId, runner.Name, ct) != JobOwnership.OtherRunner)
		{
			return false;
		}

		this._logger.LogWarning("Runner {RunnerName} tried to access job {JobId}, which belongs to another runner.", runner.Name, jobId);
		return true;
	}
}
