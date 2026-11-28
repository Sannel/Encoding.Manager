using Microsoft.Extensions.Logging.Abstractions;
using Sannel.Encoding.Runner.Features.Runner.Services;

namespace Sannel.Encoding.Runner.Tests.Features.Runner;

public class ThrottledProgressSenderTests
{
	private static readonly TimeSpan _interval = TimeSpan.FromSeconds(2);

	[Fact]
	public async Task SendsAtMostOncePerInterval()
	{
		var clock = new ManualClock();
		var sent = new List<(int, int)>();
		var sender = Create(clock, (o, t) => { sent.Add((o, t)); return Task.CompletedTask; });

		await (sender.Report(1, 5) ?? Task.CompletedTask);
		Assert.Null(sender.Report(2, 10));            // within the interval: skipped
		clock.Advance(TimeSpan.FromSeconds(1));
		Assert.Null(sender.Report(3, 15));
		clock.Advance(TimeSpan.FromSeconds(1.5));
		await (sender.Report(4, 20) ?? Task.CompletedTask);

		Assert.Equal([(1, 5), (4, 20)], sent);
	}

	[Fact]
	public async Task UnchangedProgressIsNotResent()
	{
		var clock = new ManualClock();
		var sent = 0;
		var sender = Create(clock, (_, _) => { sent++; return Task.CompletedTask; });

		await (sender.Report(10, 50) ?? Task.CompletedTask);
		clock.Advance(TimeSpan.FromSeconds(5));
		Assert.Null(sender.Report(10, 50));

		Assert.Equal(1, sent);
	}

	[Fact]
	public async Task NeverSendsTwoRequestsAtOnce()
	{
		var clock = new ManualClock();
		var release = new TaskCompletionSource();
		var inFlight = 0;
		var maxInFlight = 0;
		var sender = Create(clock, async (_, _) =>
		{
			maxInFlight = Math.Max(maxInFlight, Interlocked.Increment(ref inFlight));
			await release.Task;
			Interlocked.Decrement(ref inFlight);
		});

		var first = sender.Report(1, 1);
		clock.Advance(TimeSpan.FromSeconds(10));
		var second = sender.Report(2, 2);           // the first send is still in flight: skipped

		Assert.NotNull(first);
		Assert.Null(second);
		release.SetResult();
		await first;
		Assert.Equal(1, maxInFlight);

		clock.Advance(TimeSpan.FromSeconds(10));
		Assert.NotNull(sender.Report(3, 3));         // free again
	}

	[Fact]
	public async Task AFailedSendDoesNotStopLaterOnes()
	{
		var clock = new ManualClock();
		var calls = 0;
		var sender = Create(clock, (_, _) =>
		{
			calls++;
			return calls == 1 ? Task.FromException(new HttpRequestException("server down")) : Task.CompletedTask;
		});

		await (sender.Report(1, 1) ?? Task.CompletedTask);    // logged, not thrown
		clock.Advance(TimeSpan.FromSeconds(3));
		await (sender.Report(2, 2) ?? Task.CompletedTask);

		Assert.Equal(2, calls);
	}

	private static ThrottledProgressSender Create(ManualClock clock, Func<int, int, Task> send) =>
		new(send, _interval, clock, NullLogger.Instance);

	private sealed class ManualClock : TimeProvider
	{
		private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

		public override DateTimeOffset GetUtcNow() => this._now;

		public void Advance(TimeSpan by) => this._now += by;
	}
}
