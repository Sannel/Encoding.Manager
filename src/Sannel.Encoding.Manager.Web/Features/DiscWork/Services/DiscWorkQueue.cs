using System.Diagnostics;
using Sannel.Encoding.Manager.Web.Features.DiscWork.Dto;

namespace Sannel.Encoding.Manager.Web.Features.DiscWork.Services;

/// <inheritdoc />
/// <remarks>
/// Items are grouped per disc in a FIFO list of discs. <see cref="DiscWorkQueueWorker"/> is the single consumer: it
/// takes the first disc and drains it item by item. A disc stays active until the worker asks for its next item and
/// finds the disc's list empty, so work a disc's own items add (e.g. the interlace probes queued by its scan) runs
/// before the next disc starts.
/// </remarks>
public sealed partial class DiscWorkQueue : IDiscWorkQueue, IDisposable
{
	private readonly ILogger<DiscWorkQueue> _logger;
	private readonly object _lock = new();
	private readonly List<DiscGroup> _discs = [];
	private readonly SemaphoreSlim _signal = new(0);
	private DiscGroup? _active;
	private WorkItem? _running;
	private bool _stopped;

	public DiscWorkQueue(ILogger<DiscWorkQueue> logger) => this._logger = logger;

	/// <inheritdoc />
	public event Action? Changed;

	/// <summary>Normalizes a disc key (full path, no trailing separator) so different spellings group together.</summary>
	public static string NormalizeKey(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

	/// <inheritdoc />
	public Task<T> EnqueueAsync<T>(DiscWorkKind kind, string discKey, string description, Func<CancellationToken, Task<T>> work, CancellationToken ct = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(discKey);
		ArgumentNullException.ThrowIfNull(work);
		if (ct.IsCancellationRequested)
		{
			return Task.FromCanceled<T>(ct);
		}

		var item = new WorkItem<T>(kind, NormalizeKey(discKey), description, work);
		lock (this._lock)
		{
			if (this._stopped)
			{
				return Task.FromCanceled<T>(new CancellationToken(canceled: true));
			}

			var group = this._discs.Find(g => g.Key == item.DiscKey);
			if (group is null)
			{
				group = new DiscGroup(item.DiscKey);
				this._discs.Add(group);
			}

			group.Items.Add(item);
		}

		if (ct.CanBeCanceled)
		{
			item.Registration = ct.Register(() => this.CancelPending(item, ct));
		}

		LogQueued(this._logger, kind, item.DiscKey, description);
		this._signal.Release();
		this.RaiseChanged();
		return item.Task;
	}

	/// <inheritdoc />
	public int? GetDiscPosition(string discKey)
	{
		var key = NormalizeKey(discKey);
		lock (this._lock)
		{
			var position = 0;
			foreach (var group in this._discs)
			{
				// An active disc whose work is all done only lingers until the worker takes its next item.
				var finished = group.Items.Count == 0 && this._running?.DiscKey != group.Key;
				if (group.Key == key)
				{
					return finished ? null : position;
				}

				if (!finished)
				{
					position++;
				}
			}

			return null;
		}
	}

	/// <inheritdoc />
	public DiscWorkQueueSnapshot GetSnapshot()
	{
		lock (this._lock)
		{
			var active = this._running is not null || this._active?.Items.Count > 0 ? this._active?.Key : null;
			return new DiscWorkQueueSnapshot
			{
				ActiveDisc = active,
				Running = this._running?.ToInfo(),
				Pending = this._discs.SelectMany(g => g.Items).Select(i => i.ToInfo()).ToList(),
			};
		}
	}

	/// <summary>Waits for and returns the next item to run (called by the worker only).</summary>
	internal async Task<WorkItem> TakeNextAsync(CancellationToken ct)
	{
		while (true)
		{
			await this._signal.WaitAsync(ct);
			WorkItem item;
			lock (this._lock)
			{
				if (this._active is { Items.Count: 0 })
				{
					this._discs.Remove(this._active);
					this._active = null;
				}

				this._active ??= this._discs.FirstOrDefault(g => g.Items.Count > 0);
				if (this._active is not { } active)
				{
					// A cancelled item left a spare signal behind.
					continue;
				}

				item = active.Items[0];
				active.Items.RemoveAt(0);
				item.StartedAt = DateTimeOffset.UtcNow;
				this._running = item;
			}

			this.RaiseChanged();
			return item;
		}
	}

	/// <summary>Runs one item taken with <see cref="TakeNextAsync"/> and completes its task (called by the worker only).</summary>
	internal async Task RunAsync(WorkItem item, CancellationToken stoppingToken)
	{
		item.Registration.Dispose();
		LogStarted(this._logger, item.Kind, item.DiscKey, item.Description);
		var stopwatch = Stopwatch.StartNew();
		Exception? failure = null;
		try
		{
			await item.ExecuteAsync(stoppingToken);
		}
		catch (Exception ex)
		{
			failure = ex;
		}
		finally
		{
			lock (this._lock)
			{
				this._running = null;
			}

			this.RaiseChanged();
		}

		if (failure is OperationCanceledException && stoppingToken.IsCancellationRequested)
		{
			item.Cancel(stoppingToken);
		}
		else if (failure is not null)
		{
			LogFailed(this._logger, failure, stopwatch.Elapsed, item.Kind, item.DiscKey);
			item.Fail(failure);
		}
		else
		{
			LogFinished(this._logger, stopwatch.Elapsed, item.Kind, item.DiscKey);
		}
	}

	/// <summary>Stops accepting work and cancels every pending item (called by the worker on shutdown).</summary>
	internal void Stop()
	{
		List<WorkItem> pending;
		lock (this._lock)
		{
			this._stopped = true;
			pending = this._discs.SelectMany(g => g.Items).ToList();
			this._discs.Clear();
			this._active = null;
		}

		var cancelled = new CancellationToken(canceled: true);
		foreach (var item in pending)
		{
			item.Registration.Dispose();
			item.Cancel(cancelled);
		}

		this.RaiseChanged();
	}

	private void CancelPending(WorkItem item, CancellationToken ct)
	{
		lock (this._lock)
		{
			var group = this._discs.Find(g => g.Key == item.DiscKey);
			if (group is null || !group.Items.Remove(item))
			{
				// Already running or finished.
				return;
			}

			if (group.Items.Count == 0 && !ReferenceEquals(group, this._active))
			{
				this._discs.Remove(group);
			}
		}

		item.Cancel(ct);
		this.RaiseChanged();
	}

	/// <summary>Notifies <see cref="Changed"/> subscribers one by one, so a failing handler never breaks the queue or the others.</summary>
	private void RaiseChanged()
	{
		if (this.Changed is not { } changed)
		{
			return;
		}

		foreach (var handler in changed.GetInvocationList().Cast<Action>())
		{
			try
			{
				handler();
			}
			catch (Exception ex)
			{
				LogChangedHandlerFailed(this._logger, ex);
			}
		}
	}

	public void Dispose() => this._signal.Dispose();

	// Source-generated logging: no boxing or message parsing per call on the queue's hot path.
	[LoggerMessage(Level = LogLevel.Debug, Message = "Queued {Kind} for {Disc}: {Description}")]
	private static partial void LogQueued(ILogger logger, DiscWorkKind kind, string disc, string description);

	[LoggerMessage(Level = LogLevel.Information, Message = "Disc work started: {Kind} for {Disc} ({Description})")]
	private static partial void LogStarted(ILogger logger, DiscWorkKind kind, string disc, string description);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Disc work failed after {Elapsed}: {Kind} for {Disc}")]
	private static partial void LogFailed(ILogger logger, Exception exception, TimeSpan elapsed, DiscWorkKind kind, string disc);

	[LoggerMessage(Level = LogLevel.Information, Message = "Disc work finished in {Elapsed}: {Kind} for {Disc}")]
	private static partial void LogFinished(ILogger logger, TimeSpan elapsed, DiscWorkKind kind, string disc);

	[LoggerMessage(Level = LogLevel.Warning, Message = "A disc work queue Changed handler threw")]
	private static partial void LogChangedHandlerFailed(ILogger logger, Exception exception);

	private sealed class DiscGroup(string key)
	{
		public string Key { get; } = key;

		public List<WorkItem> Items { get; } = [];
	}

	/// <summary>One queued unit of work.</summary>
	// Not a C# 15 `closed` class: a closed base requires derived generics to use their type parameter in the base type
	// (CS9383), which WorkItem<T> : WorkItem does not.
	internal abstract class WorkItem(DiscWorkKind kind, string discKey, string description)
	{
		public DiscWorkKind Kind { get; } = kind;

		public string DiscKey { get; } = discKey;

		public string Description { get; } = description;

		public DateTimeOffset EnqueuedAt { get; } = DateTimeOffset.UtcNow;

		public DateTimeOffset? StartedAt { get; set; }

		public CancellationTokenRegistration Registration { get; set; }

		/// <summary>Runs the work and completes the item's task with its result; throws when the work throws.</summary>
		public abstract Task ExecuteAsync(CancellationToken ct);

		public abstract void Cancel(CancellationToken ct);

		public abstract void Fail(Exception ex);

		public DiscWorkItemInfo ToInfo() => new()
		{
			Kind = this.Kind,
			DiscKey = this.DiscKey,
			Description = this.Description,
			EnqueuedAt = this.EnqueuedAt,
			StartedAt = this.StartedAt,
		};
	}

	private sealed class WorkItem<T>(DiscWorkKind kind, string discKey, string description, Func<CancellationToken, Task<T>> work)
		: WorkItem(kind, discKey, description)
	{
		// Continuations run off the worker so a caller's follow-up never delays (or deadlocks) the queue.
		private readonly TaskCompletionSource<T> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public Task<T> Task => this._completion.Task;

		public override async Task ExecuteAsync(CancellationToken ct) => this._completion.TrySetResult(await work(ct));

		public override void Cancel(CancellationToken ct) => this._completion.TrySetCanceled(ct);

		public override void Fail(Exception ex)
		{
			if (ex is OperationCanceledException oce)
			{
				this._completion.TrySetCanceled(oce.CancellationToken);
			}
			else
			{
				this._completion.TrySetException(ex);
			}
		}
	}
}
