namespace Sannel.Encoding.Runner.Features.Runner.Services;

/// <summary>
/// Sends encode progress to the server without flooding it. HandBrake reports progress many times a second; this sends
/// a value only when it changed, at most once per <c>interval</c>, and never more than one request at a time, so
/// updates arrive in order and the latest value wins. Terminal statuses are sent directly, not through this class.
/// </summary>
public sealed class ThrottledProgressSender
{
	private readonly Func<int, int, Task> _send;
	private readonly TimeSpan _interval;
	private readonly TimeProvider _time;
	private readonly ILogger _logger;
	private readonly SemaphoreSlim _gate = new(1, 1);
	private DateTimeOffset _lastSentAt = DateTimeOffset.MinValue;
	private (int Overall, int Track) _lastSent = (-1, -1);

	/// <param name="send">Sends (overallPercent, currentTrackPercent) to the server.</param>
	/// <param name="interval">Minimum time between two sends.</param>
	/// <param name="time">Clock (a fake one in tests).</param>
	/// <param name="logger">Logs failed sends (they are not retried; the next report supersedes them).</param>
	public ThrottledProgressSender(Func<int, int, Task> send, TimeSpan interval, TimeProvider time, ILogger logger)
	{
		this._send = send;
		this._interval = interval;
		this._time = time;
		this._logger = logger;
	}

	/// <summary>Records the latest progress and sends it if it is due. Returns the send task, or null when skipped.</summary>
	public Task? Report(int overallPercent, int currentTrackPercent)
	{
		if (!this._gate.Wait(0))
		{
			// A send is in flight; this value is superseded by a later report.
			return null;
		}

		var now = this._time.GetUtcNow();
		if ((overallPercent, currentTrackPercent) == this._lastSent || now - this._lastSentAt < this._interval)
		{
			this._gate.Release();
			return null;
		}

		this._lastSent = (overallPercent, currentTrackPercent);
		this._lastSentAt = now;
		return this.SendAsync(overallPercent, currentTrackPercent);
	}

	private async Task SendAsync(int overallPercent, int currentTrackPercent)
	{
		try
		{
			await this._send(overallPercent, currentTrackPercent);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			this._logger.LogWarning(ex, "Progress update ({Overall}%/{Track}%) failed; the next update supersedes it.", overallPercent, currentTrackPercent);
		}
		catch (OperationCanceledException)
		{
			// The encode is stopping.
		}
		finally
		{
			this._gate.Release();
		}
	}
}
