using Microsoft.Extensions.Options;
using Sannel.Encoding.Manager.Web.Features.Verification.Options;
using Sannel.Encoding.Manager.Web.Features.Verification.Services;

namespace Sannel.Encoding.Manager.Web.Features.Verification.BackgroundServices;

/// <summary>
/// The only consumer of the output verification queue: verifies and moves one encoded file at a time, then settles
/// the jobs whose files are all done.
/// </summary>
public class OutputVerificationWorker : BackgroundService
{
	private readonly IOutputVerificationService _service;
	private readonly VerificationOptions _options;
	private readonly ILogger<OutputVerificationWorker> _logger;

	public OutputVerificationWorker(
		IOutputVerificationService service,
		IOptions<VerificationOptions> options,
		ILogger<OutputVerificationWorker> logger)
	{
		this._service = service;
		this._options = options.Value;
		this._logger = logger;
	}

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		// Let the host finish starting (migrations run before hosted services, but do not hold startup up).
		await Task.Yield();

		try
		{
			await this._service.ResetInterruptedAsync(stoppingToken).ConfigureAwait(false);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			this._logger.LogError(ex, "Output verification could not reset interrupted files.");
		}

		while (!stoppingToken.IsCancellationRequested)
		{
			var worked = false;
			try
			{
				worked = await this._service.ProcessNextAsync(stoppingToken).ConfigureAwait(false);
				await this._service.FinalizeReadyJobsAsync(stoppingToken).ConfigureAwait(false);
			}
			catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
			{
				break;
			}
			catch (Exception ex)
			{
				worked = false;
				this._logger.LogError(ex, "Error in the output verification cycle.");
			}

			if (!worked)
			{
				try
				{
					await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, this._options.PollIntervalSeconds)), stoppingToken).ConfigureAwait(false);
				}
				catch (OperationCanceledException)
				{
					break;
				}
			}
		}
	}
}
