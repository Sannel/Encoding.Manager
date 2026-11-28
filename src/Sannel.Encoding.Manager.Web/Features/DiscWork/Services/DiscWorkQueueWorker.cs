namespace Sannel.Encoding.Manager.Web.Features.DiscWork.Services;

/// <summary>The single consumer of <see cref="DiscWorkQueue"/>: runs disc work one item at a time.</summary>
public sealed class DiscWorkQueueWorker : BackgroundService
{
	private readonly DiscWorkQueue _queue;

	public DiscWorkQueueWorker(DiscWorkQueue queue) => this._queue = queue;

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		// Let host startup finish before the first item runs.
		await Task.Yield();
		try
		{
			while (!stoppingToken.IsCancellationRequested)
			{
				var item = await this._queue.TakeNextAsync(stoppingToken);
				await this._queue.RunAsync(item, stoppingToken);
			}
		}
		catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
		{
			// Shutting down.
		}
		finally
		{
			this._queue.Stop();
		}
	}
}
