using System.Collections.Concurrent;
using Sannel.Encoding.Manager.HandBrake;
using Sannel.Encoding.Manager.Web.Features.DiscWork.Dto;
using Sannel.Encoding.Manager.Web.Features.DiscWork.Services;
using Sannel.Encoding.Manager.Web.Features.Filesystem.Services;
using Sannel.Encoding.Manager.Web.Features.Interlace.Services;
using Sannel.Encoding.Manager.Web.Features.Scan.Dto;

namespace Sannel.Encoding.Manager.Web.Features.Scan.Services;

/// <inheritdoc />
public class BackgroundScanCoordinator : IBackgroundScanCoordinator
{
	private static readonly TimeSpan _retention = TimeSpan.FromMinutes(30);

	private readonly IFilesystemService _filesystemService;
	// Resolved lazily: HandBrakeService throws from its constructor when HandBrakeCLI is missing, and that
	// must only fail scans — not every tool that happens to depend on this coordinator.
	private readonly IServiceProvider _services;
	private readonly IDiscWorkQueue _queue;
	private readonly IHostApplicationLifetime _lifetime;
	private readonly ILogger<BackgroundScanCoordinator> _logger;
	private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
	private readonly object _startLock = new();

	public BackgroundScanCoordinator(
		IFilesystemService filesystemService,
		IServiceProvider services,
		IDiscWorkQueue queue,
		IHostApplicationLifetime lifetime,
		ILogger<BackgroundScanCoordinator> logger)
	{
		this._filesystemService = filesystemService;
		this._services = services;
		this._queue = queue;
		this._lifetime = lifetime;
		this._logger = logger;
	}

	/// <inheritdoc />
	public async Task<ScanJobStatus> StartOrGetAsync(string rootLabel, string relativePath, bool forceRescan, TimeSpan maxWait, CancellationToken ct = default)
	{
		var (physicalPath, entry) = this.GetOrStart(rootLabel, relativePath, forceRescan);
		if (!entry.Task.IsCompleted && maxWait > TimeSpan.Zero)
		{
			try
			{
				await entry.Task.WaitAsync(maxWait, ct);
			}
			catch (TimeoutException)
			{
				// Still queued or running — the caller polls.
			}
			catch (Exception) when (entry.Task.IsCompleted)
			{
				// The scan itself failed; ToStatus reports it as Failed.
			}
		}

		return this.ToStatus(entry, physicalPath);
	}

	/// <inheritdoc />
	public Task<ScanJobStatus> StartOrJoin(string rootLabel, string relativePath, bool forceRescan)
	{
		var (physicalPath, entry) = this.GetOrStart(rootLabel, relativePath, forceRescan);
		return this.WaitForCompletionAsync(entry, physicalPath);
	}

	/// <inheritdoc />
	public ScanJobStatus? GetStatus(string rootLabel, string relativePath)
	{
		var physicalPath = this._filesystemService.ResolvePhysicalPath(rootLabel, relativePath);
		this.EvictExpired();
		return this._entries.TryGetValue(physicalPath, out var entry) ? this.ToStatus(entry, physicalPath) : null;
	}

	private (string PhysicalPath, Entry Entry) GetOrStart(string rootLabel, string relativePath, bool forceRescan)
	{
		var physicalPath = this._filesystemService.ResolvePhysicalPath(rootLabel, relativePath);
		this.EvictExpired();

		lock (this._startLock)
		{
			// Re-run when forced, or when the last attempt failed (e.g. HandBrake was installed since).
			if (!this._entries.TryGetValue(physicalPath, out var entry)
				|| (entry.Task.IsCompleted && (forceRescan || !entry.Task.IsCompletedSuccessfully || !entry.Task.Result.IsSuccess)))
			{
				entry = this.Start(physicalPath, forceRescan);
				this._entries[physicalPath] = entry;
			}

			return (physicalPath, entry);
		}
	}

	private async Task<ScanJobStatus> WaitForCompletionAsync(Entry entry, string physicalPath)
	{
		try
		{
			await entry.Task;
		}
		catch (Exception)
		{
			// Reported as Failed by ToStatus.
		}

		return this.ToStatus(entry, physicalPath);
	}

	private ScanJobStatus ToStatus(Entry entry, string physicalPath)
	{
		var status = entry.ToStatus(physicalPath);
		return status.State == BackgroundJobState.Queued
			? new ScanJobStatus { State = status.State, PhysicalPath = physicalPath, StartedAt = status.StartedAt, QueuePosition = this._queue.GetDiscPosition(physicalPath) }
			: status;
	}

	private Entry Start(string physicalPath, bool forceRescan)
	{
		var entry = new Entry { StartedAt = DateTimeOffset.UtcNow };
		// Queued synchronously: anything the caller queues for this disc next runs after the scan.
		entry.Task = this.RunAsync(entry, physicalPath, forceRescan);
		return entry;
	}

	private async Task<HandBrakeScanResult> RunAsync(Entry entry, string physicalPath, bool forceRescan)
	{
		try
		{
			return await this._queue.EnqueueAsync(
				DiscWorkKind.Scan,
				physicalPath,
				forceRescan ? "HandBrake scan (forced)" : "HandBrake scan",
				async token =>
				{
					entry.RunningSince = DateTimeOffset.UtcNow;
					var handBrake = this._services.GetRequiredService<IHandBrakeService>();
					var result = await handBrake.ScanAsync(physicalPath, forceRescan, token);
					if (result.IsSuccess)
					{
						// Queued while this disc is still active, so its probes run before the next disc starts.
						await this.StartInterlaceProbesAsync(physicalPath, result, token);
					}

					return result;
				},
				this._lifetime.ApplicationStopping);
		}
		catch (Exception ex)
		{
			this._logger.LogError(ex, "Background scan failed for {Path}", physicalPath);
			throw;
		}
		finally
		{
			entry.CompletedAt = DateTimeOffset.UtcNow;
		}
	}

	/// <summary>
	/// Queues the background interlace probes for the scanned titles (Blu-ray titles at least 30 s long; DVDs need none)
	/// so verdicts are ready, or on their way, when the scan result is first shown.
	/// </summary>
	private async Task StartInterlaceProbesAsync(string physicalPath, HandBrakeScanResult result, CancellationToken token)
	{
		try
		{
			var interlace = this._services.GetRequiredService<IInterlaceService>();
			var titles = result.Titles.Where(t => t.Duration >= TimeSpan.FromSeconds(30)).ToList();
			await interlace.GetDiscTitlesAsync(physicalPath, titles, token);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			this._logger.LogWarning(ex, "Could not start interlace probes for {Path}", physicalPath);
		}
	}

	private void EvictExpired()
	{
		var cutoff = DateTimeOffset.UtcNow - _retention;
		foreach (var (key, entry) in this._entries)
		{
			if (entry.CompletedAt is { } completed && completed < cutoff)
			{
				this._entries.TryRemove(key, out _);
			}
		}
	}

	private sealed class Entry
	{
		public Task<HandBrakeScanResult> Task { get; set; } = default!;

		public DateTimeOffset StartedAt { get; init; }

		/// <summary>Set when the disc work queue starts the scan.</summary>
		public DateTimeOffset? RunningSince { get; set; }

		public DateTimeOffset? CompletedAt { get; set; }

		public ScanJobStatus ToStatus(string physicalPath)
		{
			if (!this.Task.IsCompleted)
			{
				return new ScanJobStatus
				{
					State = this.RunningSince is null ? BackgroundJobState.Queued : BackgroundJobState.Running,
					PhysicalPath = physicalPath,
					StartedAt = this.StartedAt,
				};
			}

			if (this.Task.IsCompletedSuccessfully)
			{
				var result = this.Task.Result;
				return result.IsSuccess
					? new ScanJobStatus { State = BackgroundJobState.Completed, PhysicalPath = physicalPath, StartedAt = this.StartedAt, CompletedAt = this.CompletedAt, Result = result }
					: new ScanJobStatus { State = BackgroundJobState.Failed, PhysicalPath = physicalPath, StartedAt = this.StartedAt, CompletedAt = this.CompletedAt, Error = result.Error?.Message ?? "HandBrake scan failed." };
			}

			return new ScanJobStatus
			{
				State = BackgroundJobState.Failed,
				PhysicalPath = physicalPath,
				StartedAt = this.StartedAt,
				CompletedAt = this.CompletedAt,
				Error = this.Task.Exception?.GetBaseException().Message ?? "Scan was cancelled.",
			};
		}
	}
}
