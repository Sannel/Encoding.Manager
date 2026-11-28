using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Sannel.Encoding.Manager.DiscMenu.Model;
using Sannel.Encoding.Manager.Web.Features.Data;
using Sannel.Encoding.Manager.Web.Features.DiscMenu.Dto;
using Sannel.Encoding.Manager.Web.Features.DiscMenu.Entities;
using Sannel.Encoding.Manager.Web.Features.DiscMenu.Options;
using Sannel.Encoding.Manager.Web.Features.DiscWork.Dto;
using Sannel.Encoding.Manager.Web.Features.DiscWork.Services;
using Sannel.Encoding.Manager.Web.Features.Filesystem.Services;
using Sannel.Encoding.Manager.Web.Features.Scan.Dto;
using Sannel.Encoding.Manager.Web.Features.Scan.Services;

namespace Sannel.Encoding.Manager.Web.Features.DiscMenu.Services;

/// <inheritdoc />
public sealed class DiscMenuService : IDiscMenuService
{
	private readonly IDbContextFactory<AppDbContext> _dbFactory;
	private readonly IFilesystemService _filesystemService;
	private readonly IBackgroundScanCoordinator _scanCoordinator;
	private readonly IDiscMenuProbeRunner _probeRunner;
	private readonly IDiscWorkQueue _queue;
	private readonly IHostApplicationLifetime _lifetime;
	private readonly DiscMenuOptions _options;
	private readonly ILogger<DiscMenuService> _logger;
	private readonly ConcurrentDictionary<string, Job> _jobs = new(StringComparer.Ordinal);
	private readonly object _startLock = new();

	public DiscMenuService(
		IDbContextFactory<AppDbContext> dbFactory,
		IFilesystemService filesystemService,
		IBackgroundScanCoordinator scanCoordinator,
		IDiscMenuProbeRunner probeRunner,
		IDiscWorkQueue queue,
		IHostApplicationLifetime lifetime,
		IOptions<DiscMenuOptions> options,
		ILogger<DiscMenuService> logger)
	{
		this._dbFactory = dbFactory;
		this._filesystemService = filesystemService;
		this._scanCoordinator = scanCoordinator;
		this._probeRunner = probeRunner;
		this._queue = queue;
		this._lifetime = lifetime;
		this._options = options.Value;
		this._logger = logger;
	}

	/// <inheritdoc />
	public async Task<DiscMenuJobStatus> StartOrGetAsync(string rootLabel, string relativePath, bool forceRefresh, TimeSpan maxWait, CancellationToken ct = default)
	{
		var physical = this._filesystemService.ResolvePhysicalPath(rootLabel, relativePath);
		var discType = DetectDiscType(physical)
			?? throw new ArgumentException("The path is not a DVD (VIDEO_TS) or Blu-ray (BDMV) folder.", nameof(relativePath));

		if (!this._options.Enabled)
		{
			return new DiscMenuJobStatus { State = DiscMenuJobState.Unavailable, Error = "Disc menu inspection is disabled (DiscMenu:Enabled)." };
		}

		if (!forceRefresh && await this.LoadCachedAsync(physical, ct) is { } cached)
		{
			return cached;
		}

		Job job;
		lock (this._startLock)
		{
			if (!this._jobs.TryGetValue(physical, out job!) || (job.Task.IsCompleted && (forceRefresh || job.Task.Result.State != DiscMenuJobState.Completed)))
			{
				job = new Job(DateTimeOffset.UtcNow);
				// Blu-ray playlists are mapped to HandBrake titles through the scan (for DVDs it only validates titles).
				// The scan is queued first (or joined), then the probe right behind it, so both run while this disc is
				// active in the disc work queue.
				var scan = this._scanCoordinator.StartOrJoin(rootLabel, relativePath, false);
				job.Task = this.InspectAsync(physical, discType, job, scan);
				this._jobs[physical] = job;
			}
		}

		if (!job.Task.IsCompleted && maxWait > TimeSpan.Zero)
		{
			try
			{
				await job.Task.WaitAsync(maxWait, ct);
			}
			catch (TimeoutException)
			{
				// Still running — the caller polls.
			}
		}

		return this.ToStatus(job, physical);
	}

	/// <inheritdoc />
	public async Task<DiscMenuJobStatus?> GetStatusAsync(string rootLabel, string relativePath, CancellationToken ct = default)
	{
		var physical = this._filesystemService.ResolvePhysicalPath(rootLabel, relativePath);
		if (this._jobs.TryGetValue(physical, out var job))
		{
			return this.ToStatus(job, physical);
		}

		return await this.LoadCachedAsync(physical, ct);
	}

	/// <inheritdoc />
	public async Task<(byte[] Png, MenuNode Menu)?> GetScreenshotAsync(string rootLabel, string relativePath, string menuId, bool annotated, int? buttonNumber = null, CancellationToken ct = default)
	{
		var status = await this.GetStatusAsync(rootLabel, relativePath, ct);
		if (status is not { State: DiscMenuJobState.Completed, Map: { } map, ScreenshotFolder: { } folder })
		{
			return null;
		}

		var menu = map.Menus.FirstOrDefault(m => string.Equals(m.Id, menuId, StringComparison.OrdinalIgnoreCase));
		var screenshot = buttonNumber is { } number
			? menu?.Buttons.FirstOrDefault(b => b.Number == number)?.Screenshot
			: menu?.Screenshot;
		var file = screenshot is null ? null : (annotated ? screenshot.AnnotatedFile : screenshot.File);
		if (menu is null || file is null)
		{
			return null;
		}

		var path = Path.Combine(folder, Path.GetFileName(file));
		return File.Exists(path) ? (await File.ReadAllBytesAsync(path, ct), menu) : null;
	}

	/// <summary>
	/// Queues the menu probe for the disc (synchronously, before the first await) and finishes the job once it ran.
	/// Never throws: failures become a Failed status.
	/// </summary>
	private async Task<DiscMenuJobStatus> InspectAsync(string physical, string discType, Job job, Task<ScanJobStatus> scan)
	{
		var stopping = this._lifetime.ApplicationStopping;
		var folder = this.ScreenshotFolderFor(physical);
		try
		{
			var result = await this._queue.EnqueueAsync(DiscWorkKind.MenuInspection, physical, $"Menu inspection ({discType})", token =>
			{
				job.RunningSince = DateTimeOffset.UtcNow;
				if (Directory.Exists(folder))
				{
					Directory.Delete(folder, recursive: true);
				}

				Directory.CreateDirectory(folder);
				return this._probeRunner.RunAsync(physical, discType, folder, token);
			}, stopping);

			if (result.Map is not { } map)
			{
				return new DiscMenuJobStatus
				{
					State = result.Unavailable ? DiscMenuJobState.Unavailable : DiscMenuJobState.Failed,
					StartedAt = job.StartedAt,
					Error = result.Error,
				};
			}

			// The scan was queued ahead of the probe, so it has finished by now.
			var scanStatus = await scan;
			HandBrakeTitleMapper.Fill(map, scanStatus.State == BackgroundJobState.Completed ? scanStatus.Result?.Titles : null);
			await this.SaveCacheAsync(physical, map, folder, stopping);
			return new DiscMenuJobStatus { State = DiscMenuJobState.Completed, StartedAt = job.StartedAt, Map = map, ScreenshotFolder = folder };
		}
		catch (Exception ex)
		{
			this._logger.LogError(ex, "Disc menu inspection failed for {Path}", physical);
			return new DiscMenuJobStatus { State = DiscMenuJobState.Failed, StartedAt = job.StartedAt, Error = ex.Message };
		}
	}

	private DiscMenuJobStatus ToStatus(Job job, string physical)
	{
		if (job.Task.IsCompleted)
		{
			return job.Task.Result;
		}

		return job.RunningSince is null
			? new DiscMenuJobStatus { State = DiscMenuJobState.Queued, StartedAt = job.StartedAt, QueuePosition = this._queue.GetDiscPosition(physical) }
			: new DiscMenuJobStatus { State = DiscMenuJobState.Inspecting, StartedAt = job.StartedAt };
	}

	private async Task<DiscMenuJobStatus?> LoadCachedAsync(string physical, CancellationToken ct)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct);
		var row = await ctx.DiscMenuCache.AsNoTracking().FirstOrDefaultAsync(c => c.InputPath == physical, ct);
		if (row is null || row.ProbeVersion != DiscMenuMap.CurrentProbeVersion)
		{
			return null;
		}

		var map = DiscMenuJson.Deserialize(row.MenuJson);
		return map is null
			? null
			: new DiscMenuJobStatus { State = DiscMenuJobState.Completed, StartedAt = row.CachedAt, Map = map, ScreenshotFolder = row.ScreenshotFolder };
	}

	private async Task SaveCacheAsync(string physical, DiscMenuMap map, string folder, CancellationToken ct)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct);
		var row = await ctx.DiscMenuCache.FirstOrDefaultAsync(c => c.InputPath == physical, ct);
		if (row is null)
		{
			row = new DiscMenuCache { InputPath = physical };
			ctx.DiscMenuCache.Add(row);
		}

		row.DiscType = map.DiscType;
		row.MenuJson = DiscMenuJson.Serialize(map);
		row.ScreenshotFolder = folder;
		row.ProbeVersion = map.ProbeVersion;
		row.CachedAt = DateTimeOffset.UtcNow;
		await ctx.SaveChangesAsync(ct);
	}

	private string ScreenshotFolderFor(string physical)
	{
		var root = Path.IsPathRooted(this._options.OutputPath)
			? this._options.OutputPath
			: Path.Combine(DataRoot(this._options.ContentRootPath), this._options.OutputPath);
		var name = Convert.ToHexStringLower(SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(physical)));
		return Path.Combine(root, name);
	}

	/// <summary>
	/// Base folder for relative output paths. On Windows the app is usually installed under Program Files, which a
	/// service account cannot write to, so data goes under %ProgramData%\SannelEncodingManager instead.
	/// </summary>
	internal static string DataRoot(string contentRootPath) =>
		OperatingSystem.IsWindows()
			? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SannelEncodingManager")
			: contentRootPath;

	/// <summary>"dvd" for a VIDEO_TS rip, "bluray" for a BDMV rip, else null.</summary>
	internal static string? DetectDiscType(string physical)
	{
		if (!Directory.Exists(physical))
		{
			return null;
		}

		var name = Path.GetFileName(physical.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
		if (name.Equals("VIDEO_TS", StringComparison.OrdinalIgnoreCase) || Directory.Exists(Path.Combine(physical, "VIDEO_TS")))
		{
			return "dvd";
		}

		return name.Equals("BDMV", StringComparison.OrdinalIgnoreCase) || Directory.Exists(Path.Combine(physical, "BDMV"))
			? "bluray"
			: null;
	}

	private sealed class Job(DateTimeOffset startedAt)
	{
		public DateTimeOffset StartedAt { get; } = startedAt;

		/// <summary>Set when the disc work queue starts the probe.</summary>
		public DateTimeOffset? RunningSince { get; set; }

		public Task<DiscMenuJobStatus> Task { get; set; } = default!;
	}
}
