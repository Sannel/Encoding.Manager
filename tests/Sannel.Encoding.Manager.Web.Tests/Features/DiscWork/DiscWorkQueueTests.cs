using System.Collections.Concurrent;
using Microsoft.Extensions.Logging.Abstractions;
using Sannel.Encoding.Manager.Web.Features.DiscWork.Dto;
using Sannel.Encoding.Manager.Web.Features.DiscWork.Services;

namespace Sannel.Encoding.Manager.Web.Tests.Features.DiscWork;

public class DiscWorkQueueTests
{
	private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);
	private static readonly string _discA = Path.Combine(Path.GetTempPath(), "discs", "A");
	private static readonly string _discB = Path.Combine(Path.GetTempPath(), "discs", "B");
	private static readonly string _discC = Path.Combine(Path.GetTempPath(), "discs", "C");

	[Fact]
	public async Task OnlyOneItemRunsAtATime()
	{
		await using var harness = await Harness.StartAsync();
		var running = 0;
		var maxRunning = 0;
		var tasks = new List<Task<int>>();
		foreach (var disc in new[] { _discA, _discB, _discA, _discC, _discB, _discC })
		{
			tasks.Add(harness.Queue.EnqueueAsync(DiscWorkKind.Scan, disc, "work", async _ =>
			{
				var now = Interlocked.Increment(ref running);
				InterlockedMax(ref maxRunning, now);
				await Task.Delay(20);
				Interlocked.Decrement(ref running);
				return now;
			}));
		}

		await Task.WhenAll(tasks).WaitAsync(_timeout);
		Assert.Equal(1, maxRunning);
	}

	[Fact]
	public async Task ActiveDiscIsDrainedBeforeTheNextDiscStarts()
	{
		await using var harness = await Harness.StartAsync();
		var order = new ConcurrentQueue<string>();
		var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

		var a1 = harness.Queue.EnqueueAsync(DiscWorkKind.Scan, _discA, "A1", async _ =>
		{
			order.Enqueue("A1");
			started.SetResult();
			await release.Task;
			return true;
		});
		await started.Task.WaitAsync(_timeout);

		var b1 = harness.Queue.EnqueueAsync(DiscWorkKind.Scan, _discB, "B1", Record(order, "B1"));
		// Added after B1, but disc A is active, so it runs first.
		var a2 = harness.Queue.EnqueueAsync(DiscWorkKind.MenuInspection, _discA, "A2", Record(order, "A2"));
		var c1 = harness.Queue.EnqueueAsync(DiscWorkKind.Scan, _discC, "C1", Record(order, "C1"));
		var b2 = harness.Queue.EnqueueAsync(DiscWorkKind.InterlaceProbe, _discB, "B2", Record(order, "B2"));

		release.SetResult();
		await Task.WhenAll(a1, a2, b1, b2, c1).WaitAsync(_timeout);
		Assert.Equal(["A1", "A2", "B1", "B2", "C1"], order.ToArray());
	}

	[Fact]
	public async Task ItemsQueuedByARunningItemRunBeforeTheNextDisc()
	{
		await using var harness = await Harness.StartAsync();
		var order = new ConcurrentQueue<string>();
		var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		Task<bool>? probe = null;

		var scan = harness.Queue.EnqueueAsync(DiscWorkKind.Scan, _discA, "scan", async _ =>
		{
			started.SetResult();
			await release.Task;
			order.Enqueue("scan");
			// Like a scan queuing its titles' interlace probes: queued, not awaited.
			probe = harness.Queue.EnqueueAsync(DiscWorkKind.InterlaceProbe, _discA, "probe", Record(order, "probe"));
			return true;
		});
		await started.Task.WaitAsync(_timeout);
		var other = harness.Queue.EnqueueAsync(DiscWorkKind.Scan, _discB, "other", Record(order, "other"));

		release.SetResult();
		await Task.WhenAll(scan, other).WaitAsync(_timeout);
		await probe!.WaitAsync(_timeout);
		Assert.Equal(["scan", "probe", "other"], order.ToArray());
	}

	[Fact]
	public async Task AFailingItemFailsOnlyItself()
	{
		await using var harness = await Harness.StartAsync();
		var failing = harness.Queue.EnqueueAsync<bool>(DiscWorkKind.Scan, _discA, "boom", _ => throw new InvalidOperationException("boom"));
		var next = harness.Queue.EnqueueAsync(DiscWorkKind.Scan, _discB, "next", _ => Task.FromResult(42));

		var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => failing.WaitAsync(_timeout));
		Assert.Equal("boom", ex.Message);
		Assert.Equal(42, await next.WaitAsync(_timeout));
	}

	[Fact]
	public async Task CancellingAPendingItemRemovesIt()
	{
		await using var harness = await Harness.StartAsync();
		var (blocker, release) = await harness.BlockAsync(_discA);
		using var cts = new CancellationTokenSource();
		var ran = false;
		var cancelled = harness.Queue.EnqueueAsync(DiscWorkKind.Scan, _discB, "cancelled", _ =>
		{
			ran = true;
			return Task.FromResult(true);
		}, cts.Token);
		var after = harness.Queue.EnqueueAsync(DiscWorkKind.Scan, _discC, "after", _ => Task.FromResult(true));

		cts.Cancel();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.WaitAsync(_timeout));
		Assert.Null(harness.Queue.GetDiscPosition(_discB));

		release.SetResult();
		await Task.WhenAll(blocker, after).WaitAsync(_timeout);
		Assert.False(ran);
	}

	[Fact]
	public async Task ReportsDiscPositionsAndSnapshot()
	{
		await using var harness = await Harness.StartAsync();
		var (blocker, release) = await harness.BlockAsync(_discA);
		var b = harness.Queue.EnqueueAsync(DiscWorkKind.Scan, _discB, "B", _ => Task.FromResult(true));
		var c = harness.Queue.EnqueueAsync(DiscWorkKind.MenuInspection, _discC + Path.DirectorySeparatorChar, "C", _ => Task.FromResult(true));

		Assert.Equal(0, harness.Queue.GetDiscPosition(_discA));
		Assert.Equal(1, harness.Queue.GetDiscPosition(_discB));
		// Trailing separators do not make a different disc.
		Assert.Equal(2, harness.Queue.GetDiscPosition(_discC));
		Assert.Null(harness.Queue.GetDiscPosition(Path.Combine(Path.GetTempPath(), "discs", "Z")));

		var snapshot = harness.Queue.GetSnapshot();
		Assert.Equal(DiscWorkQueue.NormalizeKey(_discA), snapshot.ActiveDisc);
		Assert.NotNull(snapshot.Running);
		Assert.NotNull(snapshot.Running.StartedAt);
		Assert.Equal([DiscWorkKind.Scan, DiscWorkKind.MenuInspection], snapshot.Pending.Select(p => p.Kind).ToArray());

		release.SetResult();
		await Task.WhenAll(blocker, b, c).WaitAsync(_timeout);
		Assert.Null(harness.Queue.GetDiscPosition(_discA));
		Assert.Empty(harness.Queue.GetSnapshot().Pending);
	}

	[Fact]
	public async Task StoppingCancelsRunningAndPendingItems()
	{
		var harness = await Harness.StartAsync();
		var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var running = harness.Queue.EnqueueAsync(DiscWorkKind.Scan, _discA, "running", async token =>
		{
			started.SetResult();
			await Task.Delay(Timeout.Infinite, token);
			return true;
		});
		await started.Task.WaitAsync(_timeout);
		var pending = harness.Queue.EnqueueAsync(DiscWorkKind.Scan, _discB, "pending", _ => Task.FromResult(true));

		await harness.DisposeAsync();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(_timeout));
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(_timeout));
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
			harness.Queue.EnqueueAsync(DiscWorkKind.Scan, _discC, "late", _ => Task.FromResult(true)).WaitAsync(_timeout));
	}

	private static Func<CancellationToken, Task<bool>> Record(ConcurrentQueue<string> order, string name) => _ =>
	{
		order.Enqueue(name);
		return Task.FromResult(true);
	};

	[Fact]
	public async Task ChangedIsRaisedWhenItemsAreQueuedStartAndFinish()
	{
		await using var harness = await Harness.StartAsync();
		var snapshots = new ConcurrentQueue<DiscWorkQueueSnapshot>();
		harness.Queue.Changed += () => throw new InvalidOperationException("a broken subscriber");
		harness.Queue.Changed += () => snapshots.Enqueue(harness.Queue.GetSnapshot());

		var (blocker, release) = await harness.BlockAsync(_discA);
		var pending = harness.Queue.EnqueueAsync(DiscWorkKind.MenuInspection, _discB, "B1", _ => Task.FromResult(true));

		// Queued (blocker), started (blocker), queued (B1).
		Assert.Contains(snapshots, s => s.Running?.Description == "blocker");
		Assert.Contains(snapshots, s => s.Pending.Any(i => i.Description == "B1"));

		release.SetResult();
		Assert.True(await blocker.WaitAsync(_timeout, TestContext.Current.CancellationToken));
		Assert.True(await pending.WaitAsync(_timeout, TestContext.Current.CancellationToken));

		// The last change after B1 finished shows an idle queue, and the throwing subscriber broke nothing.
		var deadline = DateTime.UtcNow + _timeout;
		while (snapshots.LastOrDefault() is not { Running: null, Pending.Count: 0 } && DateTime.UtcNow < deadline)
		{
			await Task.Delay(10, TestContext.Current.CancellationToken);
		}

		Assert.True(snapshots.Last() is { Running: null, Pending.Count: 0 });
	}

	private static void InterlockedMax(ref int target, int value)
	{
		var current = Volatile.Read(ref target);
		while (value > current)
		{
			var previous = Interlocked.CompareExchange(ref target, value, current);
			if (previous == current)
			{
				return;
			}

			current = previous;
		}
	}

	private sealed class Harness : IAsyncDisposable
	{
		private readonly DiscWorkQueueWorker _worker;
		private bool _stopped;

		private Harness()
		{
			this.Queue = new DiscWorkQueue(NullLogger<DiscWorkQueue>.Instance);
			this._worker = new DiscWorkQueueWorker(this.Queue);
		}

		public DiscWorkQueue Queue { get; }

		public static async Task<Harness> StartAsync()
		{
			var harness = new Harness();
			await harness._worker.StartAsync(CancellationToken.None);
			return harness;
		}

		/// <summary>Queues an item for <paramref name="disc"/> that runs until the returned source is completed.</summary>
		public async Task<(Task<bool> Task, TaskCompletionSource Release)> BlockAsync(string disc)
		{
			var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var task = this.Queue.EnqueueAsync(DiscWorkKind.Scan, disc, "blocker", async _ =>
			{
				started.SetResult();
				await release.Task;
				return true;
			});
			await started.Task.WaitAsync(_timeout);
			return (task, release);
		}

		public async ValueTask DisposeAsync()
		{
			if (this._stopped)
			{
				return;
			}

			this._stopped = true;
			await this._worker.StopAsync(CancellationToken.None);
			this._worker.Dispose();
			this.Queue.Dispose();
		}
	}
}
