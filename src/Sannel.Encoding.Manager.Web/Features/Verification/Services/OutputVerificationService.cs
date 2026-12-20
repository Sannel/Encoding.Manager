using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Sannel.Encoding.Manager.Web.Features.Data;
using Sannel.Encoding.Manager.Web.Features.Filesystem.Services;
using Sannel.Encoding.Manager.Web.Features.Queue.Dto;
using Sannel.Encoding.Manager.Web.Features.Queue.Entities;
using Sannel.Encoding.Manager.Web.Features.Queue.Hubs;
using Sannel.Encoding.Manager.Web.Features.Queue.Services;
using Sannel.Encoding.Manager.Web.Features.Runner.Services;
using Sannel.Encoding.Manager.Web.Features.Settings.Entities;
using Sannel.Encoding.Manager.Web.Features.Shared.Services;
using Sannel.Encoding.Manager.Web.Features.Verification.Dto;
using Sannel.Encoding.Manager.Web.Features.Verification.Entities;
using Sannel.Encoding.Manager.Web.Features.Verification.Options;

namespace Sannel.Encoding.Manager.Web.Features.Verification.Services;

/// <inheritdoc />
public sealed class OutputVerificationService : IOutputVerificationService
{
	/// <summary>Queue item status while the server is still checking and moving a job's files.</summary>
	public const string VerifyingStatus = "Verifying";

	/// <summary>Shown on a job whose verified files wait in the output root because its library folder is unknown.</summary>
	public const string AwaitingCategoryMessage =
		"Waiting for a library folder: the server could not tell whether this is anime, a show or a movie. "
		+ "Choose the library folder on the job to move its verified files.";

	/// <summary>
	/// Queue item mode of a verify-only job made by <see cref="ImportAsync"/>: its files were already encoded, so it
	/// is never handed to a runner and its bad files are not encoded again.
	/// </summary>
	public const string ImportMode = "Import";

	/// <summary>File types picked up by <see cref="ImportAsync"/>.</summary>
	private static readonly HashSet<string> _mediaExtensions = new(StringComparer.OrdinalIgnoreCase)
	{
		".mkv", ".mp4", ".m4v", ".avi", ".mov", ".webm", ".ts", ".m2ts", ".wmv", ".mpg", ".mpeg",
	};

	private static readonly string[] _unsettled =
	[
		EncodeOutputFileStatus.Pending,
		EncodeOutputFileStatus.Verifying,
		EncodeOutputFileStatus.Verified,
		EncodeOutputFileStatus.Copying,
		EncodeOutputFileStatus.AwaitingCategory,
	];

	private readonly IDbContextFactory<AppDbContext> _dbFactory;
	private readonly IFilesystemService _filesystem;
	private readonly IOutputFileVerifier _verifier;
	private readonly IOutputFileMover _mover;
	private readonly ISourceLengthService _sourceLength;
	private readonly ILibraryCategoryDetector _categoryDetector;
	private readonly ILibraryDestinationResolver _destinationResolver;
	private readonly QueueChangeNotifier _notifier;
	private readonly IHubContext<QueueHub> _hubContext;
	private readonly VerificationOptions _options;
	private readonly ILogger<OutputVerificationService> _logger;

	public OutputVerificationService(
		IDbContextFactory<AppDbContext> dbFactory,
		IFilesystemService filesystem,
		IOutputFileVerifier verifier,
		IOutputFileMover mover,
		ISourceLengthService sourceLength,
		ILibraryCategoryDetector categoryDetector,
		ILibraryDestinationResolver destinationResolver,
		QueueChangeNotifier notifier,
		IHubContext<QueueHub> hubContext,
		IOptions<VerificationOptions> options,
		ILogger<OutputVerificationService> logger)
	{
		this._dbFactory = dbFactory;
		this._filesystem = filesystem;
		this._verifier = verifier;
		this._mover = mover;
		this._sourceLength = sourceLength;
		this._categoryDetector = categoryDetector;
		this._destinationResolver = destinationResolver;
		this._notifier = notifier;
		this._hubContext = hubContext;
		this._options = options.Value;
		this._logger = logger;
	}

	/// <summary>Verification is on when an output root and at least one library root are chosen.</summary>
	public static bool IsEnabled(AppSettings settings) =>
		!string.IsNullOrWhiteSpace(settings.TrackDestinationRoot)
		&& LibraryDestinationResolver.ParseRoots(settings.LibraryRoots).Count > 0;

	/// <inheritdoc />
	public async Task<bool> RegisterOutputAsync(Guid jobId, ReportedOutput output, CancellationToken ct = default)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		var settings = await LoadSettingsAsync(ctx, ct).ConfigureAwait(false);
		if (!IsEnabled(settings))
		{
			return false;
		}

		var relativePath = PathHelper.ToForwardSlash(output.RelativePath ?? string.Empty).Trim('/');
		try
		{
			// Validates that the output root is a root of this server and the path stays inside it.
			this._filesystem.ResolvePhysicalPath(settings.TrackDestinationRoot!, relativePath);
		}
		catch (ArgumentException ex)
		{
			this._logger.LogWarning(
				"Job {JobId}: the encoded file '{RelativePath}' cannot be verified ({Reason}). Check that the output root is configured on the server.",
				jobId, relativePath, ex.Message);
			return false;
		}

		if (string.IsNullOrEmpty(relativePath) || !await ctx.EncodeQueueItems.AnyAsync(i => i.Id == jobId, ct).ConfigureAwait(false))
		{
			return false;
		}

		var angle = Math.Max(1, output.Angle);
		var file = await ctx.EncodeOutputFiles
			.FirstOrDefaultAsync(f => f.QueueItemId == jobId && f.TrackIndex == output.TrackIndex && f.Angle == angle, ct)
			.ConfigureAwait(false);
		if (file is null)
		{
			file = new EncodeOutputFile { QueueItemId = jobId, TrackIndex = output.TrackIndex, Angle = angle };
			ctx.EncodeOutputFiles.Add(file);
		}
		else
		{
			file.Attempt++;
		}

		file.RelativePath = relativePath;
		file.ExpectedDurationSeconds = Math.Max(0, output.ExpectedDurationSeconds);
		file.ActualDurationSeconds = null;
		file.DestinationRootLabel = null;
		file.DestinationRelativePath = null;
		file.Status = EncodeOutputFileStatus.Pending;
		file.Error = null;
		file.CreatedAt = DateTimeOffset.UtcNow;
		file.CompletedAt = null;

		await ctx.SaveChangesAsync(ct).ConfigureAwait(false);
		await this.NotifyJobAsync(jobId, ct).ConfigureAwait(false);
		return true;
	}

	/// <inheritdoc />
	public async Task<OutputImportResult> ImportAsync(OutputImportRequest request, CancellationToken ct = default)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		var settings = await LoadSettingsAsync(ctx, ct).ConfigureAwait(false);
		if (!IsEnabled(settings))
		{
			return OutputImportResult.Failed("Output verification is off: choose an output root and at least one library root on the Settings page.");
		}

		var category = LibraryCategory.Normalize(request.LibraryCategory);
		if (category is null && !string.IsNullOrWhiteSpace(request.LibraryCategory))
		{
			return OutputImportResult.Failed($"'{request.LibraryCategory}' is not one of {string.Join(", ", LibraryCategory.All)}.");
		}

		var relativePath = PathHelper.ToForwardSlash(request.RelativePath ?? string.Empty).Trim('/');
		if (relativePath.Length == 0)
		{
			return OutputImportResult.Failed("Give a folder or file inside the output root, not the output root itself.");
		}

		string rootPath;
		string physicalPath;
		try
		{
			rootPath = this._filesystem.ResolvePhysicalPath(settings.TrackDestinationRoot!, string.Empty);
			physicalPath = this._filesystem.ResolvePhysicalPath(settings.TrackDestinationRoot!, relativePath);
		}
		catch (ArgumentException ex)
		{
			return OutputImportResult.Failed($"'{relativePath}' is not inside the output root {settings.TrackDestinationRoot}: {ex.Message}");
		}

		IEnumerable<string> found;
		if (File.Exists(physicalPath))
		{
			found = [physicalPath];
		}
		else if (Directory.Exists(physicalPath))
		{
			found = Directory.EnumerateFiles(physicalPath, "*", SearchOption.AllDirectories);
		}
		else
		{
			return OutputImportResult.Failed($"'{relativePath}' does not exist in the output root {settings.TrackDestinationRoot}.");
		}

		var files = found
			.Where(f => _mediaExtensions.Contains(Path.GetExtension(f)))
			.Select(f => PathHelper.ToForwardSlash(Path.GetRelativePath(rootPath, f)))
			.Order(StringComparer.Ordinal)
			.ToList();
		if (files.Count == 0)
		{
			return OutputImportResult.Failed($"'{relativePath}' holds no media files.");
		}

		var waiting = await ctx.EncodeOutputFiles
			.AsNoTracking()
			.Where(f => files.Contains(f.RelativePath) && _unsettled.Contains(f.Status))
			.Select(f => f.RelativePath)
			.ToListAsync(ct)
			.ConfigureAwait(false);
		if (waiting.Count > 0)
		{
			return OutputImportResult.Failed("Already waiting in the verification queue: " + string.Join(", ", waiting));
		}

		var tracks = files
			.Select(f => new EncodeTrackConfig { OutputName = Path.GetFileNameWithoutExtension(f) })
			.ToList();
		var name = string.IsNullOrWhiteSpace(request.Name) ? Path.GetFileName(relativePath) : request.Name.Trim();
		var now = DateTimeOffset.UtcNow;
		var job = new EncodeQueueItem
		{
			Name = name.Length > 200 ? name[..200] : name,
			DiscPath = relativePath,
			DiscRootLabel = settings.TrackDestinationRoot,
			Mode = ImportMode,
			Status = VerifyingStatus,
			TvdbId = request.TvdbId is > 0 ? request.TvdbId : null,
			ImdbId = string.IsNullOrWhiteSpace(request.ImdbId) ? null : request.ImdbId.Trim(),
			LibraryCategory = category,
			HoldOutputs = request.HoldOutputs,
			TracksJson = JsonSerializer.Serialize(tracks),
			CreatedAt = now,
			StartedAt = now,
			CreatedBy = request.CreatedBy,
			CreatedByObjectId = request.CreatedByObjectId,
			CreatedVia = request.CreatedVia,
			SortOrder = (await ctx.EncodeQueueItems.MaxAsync(i => (int?)i.SortOrder, ct).ConfigureAwait(false) ?? -1) + 1,
		};
		ctx.EncodeQueueItems.Add(job);
		for (var i = 0; i < files.Count; i++)
		{
			ctx.EncodeOutputFiles.Add(new EncodeOutputFile
			{
				QueueItemId = job.Id,
				TrackIndex = i,
				RelativePath = files[i],
				Status = EncodeOutputFileStatus.Pending,
				// Distinct times keep the files in name order in the queue.
				CreatedAt = now.AddMilliseconds(i),
			});
		}

		await ctx.SaveChangesAsync(ct).ConfigureAwait(false);
		this._logger.LogInformation(
			"Job {JobId}: queued {Count} file(s) from {RelativePath} for verification without encoding.", job.Id, files.Count, relativePath);
		await this.NotifyAsync(job, ct).ConfigureAwait(false);
		return new OutputImportResult { JobId = job.Id, Files = files };
	}

	/// <inheritdoc />
	public async Task<bool> ProcessNextAsync(CancellationToken ct = default)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);

		// CreatedAt is stored as ISO-8601 text in UTC, so ordering by it is chronological on both providers.
		var file = await ctx.EncodeOutputFiles
			.AsNoTracking()
			.Where(f => f.Status == EncodeOutputFileStatus.Pending || f.Status == EncodeOutputFileStatus.Verified)
			.OrderBy(f => f.CreatedAt)
			.FirstOrDefaultAsync(ct)
			.ConfigureAwait(false);
		if (file is null)
		{
			return false;
		}

		var settings = await LoadSettingsAsync(ctx, ct).ConfigureAwait(false);
		if (!IsEnabled(settings))
		{
			// Verification was turned off while files were waiting: leave them where the runner wrote them.
			await ctx.EncodeOutputFiles.Where(f => f.Id == file.Id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
			return true;
		}

		string sourcePath;
		string sourceRoot;
		try
		{
			sourceRoot = this._filesystem.ResolvePhysicalPath(settings.TrackDestinationRoot!, string.Empty);
			sourcePath = this._filesystem.ResolvePhysicalPath(settings.TrackDestinationRoot!, file.RelativePath);
		}
		catch (ArgumentException ex)
		{
			await this.SettleAsync(ctx, file, EncodeOutputFileStatus.CopyFailed, $"The output root is not configured on the server: {ex.Message}", file.ActualDurationSeconds, null, ct).ConfigureAwait(false);
			return true;
		}

		var actualSeconds = file.ActualDurationSeconds;
		if (file.Status == EncodeOutputFileStatus.Pending)
		{
			if (!await SetStatusAsync(ctx, file.Id, EncodeOutputFileStatus.Pending, EncodeOutputFileStatus.Verifying, ct).ConfigureAwait(false))
			{
				return true;
			}

			await this.NotifyJobAsync(file.QueueItemId, ct).ConfigureAwait(false);
			this._logger.LogInformation("Verifying {RelativePath} for job {JobId}", file.RelativePath, file.QueueItemId);

			var expectedSeconds = await this.ResolveExpectedSecondsAsync(ctx, file, ct).ConfigureAwait(false);
			var result = await this._verifier.VerifyAsync(sourcePath, expectedSeconds, ct).ConfigureAwait(false);
			switch (result)
			{
				case OutputCheckUnavailable unavailable:
					this._logger.LogWarning(
						"Output verification is waiting: {Reason} Job {JobId} stays in verification until ffmpeg is available.",
						unavailable.Reason, file.QueueItemId);
					await SetStatusAsync(ctx, file.Id, EncodeOutputFileStatus.Verifying, EncodeOutputFileStatus.Pending, ct).ConfigureAwait(false);
					return false;

				case OutputFileBad bad:
					this._logger.LogWarning(
						"Job {JobId}: {RelativePath} failed verification (attempt {Attempt}): {Reason}",
						file.QueueItemId, file.RelativePath, file.Attempt, bad.Reason);
					await this.SettleAsync(ctx, file, EncodeOutputFileStatus.Bad, bad.Reason, bad.DurationSeconds, null, ct).ConfigureAwait(false);
					return true;

				case OutputFileGood good:
					// Stored before the move, so a restart or a wait for a category never repeats the scan.
					actualSeconds = good.DurationSeconds;
					var verified = await ctx.EncodeOutputFiles
						.Where(f => f.Id == file.Id && f.Status == EncodeOutputFileStatus.Verifying)
						.ExecuteUpdateAsync(s => s
							.SetProperty(f => f.Status, EncodeOutputFileStatus.Verified)
							.SetProperty(f => f.ActualDurationSeconds, actualSeconds), ct)
						.ConfigureAwait(false);
					if (verified == 0)
					{
						return true;
					}

					break;
			}
		}

		await this.MoveToLibraryAsync(ctx, settings, file, sourcePath, sourceRoot, actualSeconds, ct).ConfigureAwait(false);
		return true;
	}

	/// <summary>
	/// How long the file should be; 0 when that is not to be checked. The server measures the source itself (the
	/// media file, or its own scan of the disc) and stores that on the row. When it cannot: a media file falls back
	/// to the length the runner reported, and a DVD / Blu-ray title is verified without a source length — a runner's
	/// reading of a disc is not taken as the truth.
	/// </summary>
	private async Task<double> ResolveExpectedSecondsAsync(AppDbContext ctx, EncodeOutputFile file, CancellationToken ct)
	{
		var job = await ctx.EncodeQueueItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == file.QueueItemId, ct).ConfigureAwait(false);
		if (job is not null && IsImport(job))
		{
			// An imported file has no source to compare with: only the error scan applies.
			return 0;
		}

		var measured = job is null
			? null
			: await this._sourceLength.GetExpectedSecondsAsync(job, file.TrackIndex, ct).ConfigureAwait(false);
		if (measured is not { } seconds)
		{
			if (job is null || IsMediaFileTrack(job, file.TrackIndex))
			{
				this._logger.LogInformation(
					"Job {JobId}: the server could not measure the source of {RelativePath}; using the length the runner reported.",
					file.QueueItemId, file.RelativePath);
				return file.ExpectedDurationSeconds;
			}

			this._logger.LogInformation(
				"Job {JobId}: the server has no scan of the disc for {RelativePath}; it is verified without a source length.",
				file.QueueItemId, file.RelativePath);
			seconds = 0;
		}

		await ctx.EncodeOutputFiles
			.Where(f => f.Id == file.Id)
			.ExecuteUpdateAsync(s => s.SetProperty(f => f.ExpectedDurationSeconds, seconds), ct)
			.ConfigureAwait(false);
		return seconds;
	}

	/// <summary>True for a verify-only job made by <see cref="ImportAsync"/>.</summary>
	public static bool IsImport(EncodeQueueItem job) => string.Equals(job.Mode, ImportMode, StringComparison.OrdinalIgnoreCase);

	/// <summary>True when the track is encoded from a media file rather than from a title of a DVD / Blu-ray.</summary>
	private static bool IsMediaFileTrack(EncodeQueueItem job, int trackIndex) =>
		string.Equals(job.Mode, "Files", StringComparison.OrdinalIgnoreCase)
		|| !string.IsNullOrWhiteSpace(SourceLengthService.FindTrack(job.TracksJson, trackIndex)?.SourceRelativePath);

	/// <summary>Moves a verified file into its job's library folder, or parks it when the job has no category.</summary>
	private async Task MoveToLibraryAsync(
		AppDbContext ctx,
		AppSettings settings,
		EncodeOutputFile file,
		string sourcePath,
		string sourceRoot,
		double? actualSeconds,
		CancellationToken ct)
	{
		var job = await ctx.EncodeQueueItems.FirstOrDefaultAsync(i => i.Id == file.QueueItemId, ct).ConfigureAwait(false);
		if (job is null)
		{
			return;
		}

		if (job.HoldOutputs)
		{
			this._logger.LogInformation(
				"Job {JobId}: {RelativePath} is verified and kept in the output root (the job holds its files).",
				job.Id, file.RelativePath);
			await this.SettleAsync(ctx, file, EncodeOutputFileStatus.Held, null, actualSeconds, null, ct).ConfigureAwait(false);
			return;
		}

		var category = LibraryCategory.Normalize(job.LibraryCategory);
		if (category is null)
		{
			category = await this._categoryDetector.DetectAsync(job, ct).ConfigureAwait(false);
			if (category is null)
			{
				this._logger.LogWarning(
					"Job {JobId}: {RelativePath} is verified but stays in the output root: the job's library folder (anime, show or movie) could not be detected. Set it on the job.",
					job.Id, file.RelativePath);
				job.LastError = AwaitingCategoryMessage;
				await ctx.SaveChangesAsync(ct).ConfigureAwait(false);
				await SetStatusAsync(ctx, file.Id, EncodeOutputFileStatus.Verified, EncodeOutputFileStatus.AwaitingCategory, ct).ConfigureAwait(false);
				await this.NotifyAsync(job, ct).ConfigureAwait(false);
				return;
			}

			this._logger.LogInformation("Job {JobId}: library folder detected as {Category}", job.Id, category);
			job.LibraryCategory = category;
			await ctx.SaveChangesAsync(ct).ConfigureAwait(false);
		}

		var source = new FileInfo(sourcePath);
		if (!source.Exists)
		{
			await this.SettleAsync(ctx, file, EncodeOutputFileStatus.Bad, "The file disappeared from the output root after it was verified.", actualSeconds, null, ct).ConfigureAwait(false);
			return;
		}

		LibraryDestination destination;
		switch (this._destinationResolver.Resolve(settings, category, file.RelativePath, source.Length))
		{
			case LibraryDestination found:
				destination = found;
				break;

			case LibraryDestinationUnavailable unavailable:
				this._logger.LogError(
					"Job {JobId}: {RelativePath} is good but has nowhere to go: {Reason}", job.Id, file.RelativePath, unavailable.Reason);
				await this.SettleAsync(ctx, file, EncodeOutputFileStatus.CopyFailed, unavailable.Reason, actualSeconds, null, ct).ConfigureAwait(false);
				return;

			default:
				return;
		}

		if (!await SetStatusAsync(ctx, file.Id, EncodeOutputFileStatus.Verified, EncodeOutputFileStatus.Copying, ct).ConfigureAwait(false))
		{
			return;
		}

		await this.NotifyAsync(job, ct).ConfigureAwait(false);
		try
		{
			// The tracks folder may itself be the library folder; then the file is already where it belongs.
			if (!string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(destination.PhysicalPath), StringComparison.Ordinal))
			{
				await this._mover.MoveAsync(sourcePath, destination.PhysicalPath, sourceRoot, ct).ConfigureAwait(false);
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			this._logger.LogError(
				ex, "Job {JobId}: {RelativePath} is good but could not be moved to {Root}/{Destination}",
				job.Id, file.RelativePath, destination.RootLabel, destination.RelativePath);
			await this.SettleAsync(ctx, file, EncodeOutputFileStatus.CopyFailed, $"Could not move the file to {destination.RootLabel}/{destination.RelativePath}: {ex.Message}", actualSeconds, null, ct).ConfigureAwait(false);
			return;
		}

		this._logger.LogInformation(
			"Job {JobId}: verified {RelativePath} and moved it to {Root}/{Destination}",
			job.Id, file.RelativePath, destination.RootLabel, destination.RelativePath);
		await this.SettleAsync(ctx, file, EncodeOutputFileStatus.Copied, null, actualSeconds, destination, ct).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public async Task FinalizeReadyJobsAsync(CancellationToken ct = default)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		var jobs = await ctx.EncodeQueueItems
			.Where(i => i.Status == VerifyingStatus)
			.ToListAsync(ct)
			.ConfigureAwait(false);

		foreach (var job in jobs)
		{
			var files = await ctx.EncodeOutputFiles
				.AsNoTracking()
				.Where(f => f.QueueItemId == job.Id)
				.OrderBy(f => f.TrackIndex)
				.ThenBy(f => f.Angle)
				.ToListAsync(ct)
				.ConfigureAwait(false);
			if (files.Any(f => _unsettled.Contains(f.Status)))
			{
				continue;
			}

			// A held file is good; it just stays in the output root.
			var failed = files
				.Where(f => f.Status != EncodeOutputFileStatus.Copied && f.Status != EncodeOutputFileStatus.Held)
				.ToList();
			var held = files.Count(f => f.Status == EncodeOutputFileStatus.Held);
			var canRetry = failed.Count > 0
				&& failed.All(f => f.Status == EncodeOutputFileStatus.Bad)
				&& job.VerifyAttempt < this._options.MaxRetries
				&& !IsImport(job);

			if (failed.Count == 0)
			{
				job.Status = "Finished";
				job.CompletedAt = DateTimeOffset.UtcNow;
				job.RetryTrackIndexesJson = null;
				job.LastError = null;
				this._logger.LogInformation(
					"Job {JobId}: all {Count} file(s) verified; {Held} kept in the output root, the rest moved.", job.Id, files.Count, held);
			}
			else if (canRetry)
			{
				job.VerifyAttempt++;
				await RequeueAsync(ctx, job, failed, ct).ConfigureAwait(false);
				this._logger.LogWarning(
					"Job {JobId}: {Count} file(s) failed verification; encoding them again (retry {Attempt} of {MaxRetries}).",
					job.Id, failed.Count, job.VerifyAttempt, this._options.MaxRetries);
			}
			else
			{
				job.Status = "Failed";
				job.CompletedAt = DateTimeOffset.UtcNow;
				job.LastError = Summarize(failed);
				this._logger.LogError("Job {JobId} failed on runner {RunnerName}: {Error}", job.Id, job.RunnerName, job.LastError);
			}

			await ctx.SaveChangesAsync(ct).ConfigureAwait(false);
			await this.NotifyAsync(job, ct).ConfigureAwait(false);
		}
	}

	/// <inheritdoc />
	public async Task ResetInterruptedAsync(CancellationToken ct = default)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		var rescan = await ctx.EncodeOutputFiles
			.Where(f => f.Status == EncodeOutputFileStatus.Verifying)
			.ExecuteUpdateAsync(s => s.SetProperty(f => f.Status, EncodeOutputFileStatus.Pending), ct)
			.ConfigureAwait(false);

		// A file interrupted mid-copy already passed its checks; only the move is repeated.
		var recopy = await ctx.EncodeOutputFiles
			.Where(f => f.Status == EncodeOutputFileStatus.Copying)
			.ExecuteUpdateAsync(s => s.SetProperty(f => f.Status, EncodeOutputFileStatus.Verified), ct)
			.ConfigureAwait(false);
		if (rescan + recopy > 0)
		{
			this._logger.LogInformation("Output verification: {Count} interrupted file(s) put back in the queue.", rescan + recopy);
		}
	}

	/// <inheritdoc />
	public async Task<bool> RequeueBadTracksAsync(Guid jobId, CancellationToken ct = default)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		var job = await ctx.EncodeQueueItems.FirstOrDefaultAsync(i => i.Id == jobId, ct).ConfigureAwait(false);
		if (job is null || !string.Equals(job.Status, "Failed", StringComparison.OrdinalIgnoreCase) || IsImport(job))
		{
			return false;
		}

		var failed = await ctx.EncodeOutputFiles
			.AsNoTracking()
			.Where(f => f.QueueItemId == jobId
				&& (f.Status == EncodeOutputFileStatus.Bad || f.Status == EncodeOutputFileStatus.CopyFailed))
			.ToListAsync(ct)
			.ConfigureAwait(false);
		if (failed.Count == 0)
		{
			return false;
		}

		job.VerifyAttempt = 0;
		job.IsArchived = false;
		await RequeueAsync(ctx, job, failed, ct).ConfigureAwait(false);
		await ctx.SaveChangesAsync(ct).ConfigureAwait(false);
		await this.NotifyAsync(job, ct).ConfigureAwait(false);
		return true;
	}

	/// <inheritdoc />
	public async Task<bool> VerifyAgainAsync(Guid jobId, CancellationToken ct = default)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		var job = await ctx.EncodeQueueItems.FirstOrDefaultAsync(i => i.Id == jobId, ct).ConfigureAwait(false);
		if (job is null)
		{
			return false;
		}

		// A job waiting in the queue for its re-encode still has the rejected files on disk; once a runner has it,
		// they are being overwritten.
		var isFailed = string.Equals(job.Status, "Failed", StringComparison.OrdinalIgnoreCase);
		var isWaitingForRetry = string.Equals(job.Status, "Queued", StringComparison.OrdinalIgnoreCase)
			&& !string.IsNullOrEmpty(job.RetryTrackIndexesJson);
		if (!isFailed && !isWaitingForRetry)
		{
			return false;
		}

		var rejected = await ctx.EncodeOutputFiles
			.Where(f => f.QueueItemId == jobId
				&& (f.Status == EncodeOutputFileStatus.Bad || f.Status == EncodeOutputFileStatus.CopyFailed))
			.ToListAsync(ct)
			.ConfigureAwait(false);
		if (rejected.Count == 0)
		{
			return false;
		}

		foreach (var file in rejected)
		{
			// A file that could not be moved already passed its checks: only the move is repeated.
			file.Status = file.Status == EncodeOutputFileStatus.CopyFailed
				? EncodeOutputFileStatus.Verified
				: EncodeOutputFileStatus.Pending;
			file.Error = null;
			file.CompletedAt = null;
		}

		// The rejection is being questioned, so it does not use up one of the job's re-encodes.
		job.VerifyAttempt = Math.Max(0, job.VerifyAttempt - (isWaitingForRetry ? 1 : 0));
		job.Status = VerifyingStatus;
		job.RetryTrackIndexesJson = null;
		job.LastError = null;
		job.CompletedAt = null;
		job.IsArchived = false;
		await ctx.SaveChangesAsync(ct).ConfigureAwait(false);

		this._logger.LogInformation("Job {JobId}: checking {Count} rejected file(s) again without encoding.", job.Id, rejected.Count);
		await this.NotifyAsync(job, ct).ConfigureAwait(false);
		return true;
	}

	/// <inheritdoc />
	public async Task<bool> SetCategoryAsync(Guid jobId, string? category, CancellationToken ct = default)
	{
		var normalized = LibraryCategory.Normalize(category);
		if (normalized is null && !string.IsNullOrWhiteSpace(category))
		{
			return false;
		}

		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		var job = await ctx.EncodeQueueItems.FirstOrDefaultAsync(i => i.Id == jobId, ct).ConfigureAwait(false);
		if (job is null)
		{
			return false;
		}

		job.LibraryCategory = normalized;
		if (job.LastError == AwaitingCategoryMessage)
		{
			job.LastError = null;
		}

		await ctx.SaveChangesAsync(ct).ConfigureAwait(false);

		// Parked files go back in the queue: with a category they are moved, without one detection is tried again.
		await ctx.EncodeOutputFiles
			.Where(f => f.QueueItemId == jobId && f.Status == EncodeOutputFileStatus.AwaitingCategory)
			.ExecuteUpdateAsync(s => s.SetProperty(f => f.Status, EncodeOutputFileStatus.Verified), ct)
			.ConfigureAwait(false);
		await this.NotifyAsync(job, ct).ConfigureAwait(false);
		return true;
	}

	/// <inheritdoc />
	public async Task<bool> SetHoldAsync(Guid jobId, bool hold, CancellationToken ct = default)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		var job = await ctx.EncodeQueueItems.FirstOrDefaultAsync(i => i.Id == jobId, ct).ConfigureAwait(false);
		if (job is null)
		{
			return false;
		}

		job.HoldOutputs = hold;
		if (!hold)
		{
			// Held files already passed their checks: only the move is left.
			var released = await ctx.EncodeOutputFiles
				.Where(f => f.QueueItemId == jobId && f.Status == EncodeOutputFileStatus.Held)
				.ExecuteUpdateAsync(s => s
					.SetProperty(f => f.Status, EncodeOutputFileStatus.Verified)
					.SetProperty(f => f.CompletedAt, (DateTimeOffset?)null), ct)
				.ConfigureAwait(false);
			if (released > 0 && string.Equals(job.Status, "Finished", StringComparison.OrdinalIgnoreCase))
			{
				job.Status = VerifyingStatus;
				job.CompletedAt = null;
				job.IsArchived = false;
			}

			if (released > 0)
			{
				this._logger.LogInformation("Job {JobId}: hold released; moving {Count} verified file(s) into the library.", job.Id, released);
			}
		}

		await ctx.SaveChangesAsync(ct).ConfigureAwait(false);
		await this.NotifyAsync(job, ct).ConfigureAwait(false);
		return true;
	}

	/// <inheritdoc />
	public async Task<IReadOnlyList<EncodeOutputFile>> GetFilesAsync(Guid jobId, CancellationToken ct = default)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		return await ctx.EncodeOutputFiles
			.AsNoTracking()
			.Where(f => f.QueueItemId == jobId)
			.OrderBy(f => f.TrackIndex)
			.ThenBy(f => f.Angle)
			.ToListAsync(ct)
			.ConfigureAwait(false);
	}

	/// <inheritdoc />
	public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<EncodeOutputFile>>> GetFilesAsync(IReadOnlyCollection<Guid> jobIds, CancellationToken ct = default)
	{
		if (jobIds.Count == 0)
		{
			return new Dictionary<Guid, IReadOnlyList<EncodeOutputFile>>();
		}

		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		var files = await ctx.EncodeOutputFiles
			.AsNoTracking()
			.Where(f => jobIds.Contains(f.QueueItemId))
			.OrderBy(f => f.TrackIndex)
			.ThenBy(f => f.Angle)
			.ToListAsync(ct)
			.ConfigureAwait(false);
		return files
			.GroupBy(f => f.QueueItemId)
			.ToDictionary(g => g.Key, g => (IReadOnlyList<EncodeOutputFile>)g.ToList());
	}

	/// <summary>"2 file(s) failed verification: a.mkv: Wrong length…; b.mkv: …".</summary>
	internal static string Summarize(IReadOnlyList<EncodeOutputFile> failed) =>
		RunnerJobService.TruncateError(
			$"{failed.Count} file(s) failed verification: "
			+ string.Join("; ", failed.Select(f => $"{Path.GetFileName(f.RelativePath)}: {f.Error ?? f.Status}")))!;

	/// <summary>
	/// Puts the job at the end of the queue to encode only the tracks of <paramref name="failed"/>. The runner and
	/// times of the encode that made the files are kept, so the job still shows who encoded it and when, until a
	/// runner claims it again (claiming replaces them). The end time is set so that runner's later logs are not
	/// tied to this job (<see cref="Logging.Services.LogEntryLinks"/> treats a job with no end as still running).
	/// </summary>
	private static async Task RequeueAsync(AppDbContext ctx, EncodeQueueItem job, IReadOnlyList<EncodeOutputFile> failed, CancellationToken ct)
	{
		job.RetryTrackIndexesJson = JsonSerializer.Serialize(failed.Select(f => f.TrackIndex).Distinct().Order().ToList());
		job.Status = "Queued";
		job.CompletedAt ??= DateTimeOffset.UtcNow;
		job.LastError = Summarize(failed);
		job.ProgressPercent = null;
		job.CurrentTrackProgressPercent = null;
		job.SortOrder = (await ctx.EncodeQueueItems.MaxAsync(i => (int?)i.SortOrder, ct).ConfigureAwait(false) ?? -1) + 1;
	}

	private static async Task<AppSettings> LoadSettingsAsync(AppDbContext ctx, CancellationToken ct) =>
		await ctx.AppSettings.AsNoTracking().FirstOrDefaultAsync(ct).ConfigureAwait(false) ?? new AppSettings();

	/// <summary>Moves a file from one status to another; false when it was deleted or changed meanwhile (job reset or deleted).</summary>
	private static async Task<bool> SetStatusAsync(AppDbContext ctx, Guid fileId, string from, string to, CancellationToken ct) =>
		await ctx.EncodeOutputFiles
			.Where(f => f.Id == fileId && f.Status == from)
			.ExecuteUpdateAsync(s => s.SetProperty(f => f.Status, to), ct)
			.ConfigureAwait(false) > 0;

	private async Task SettleAsync(
		AppDbContext ctx,
		EncodeOutputFile file,
		string status,
		string? error,
		double? actualSeconds,
		LibraryDestination? destination,
		CancellationToken ct)
	{
		var now = DateTimeOffset.UtcNow;
		var rootLabel = destination?.RootLabel;
		var destinationPath = destination?.RelativePath;
		await ctx.EncodeOutputFiles
			.Where(f => f.Id == file.Id)
			.ExecuteUpdateAsync(s => s
				.SetProperty(f => f.Status, status)
				.SetProperty(f => f.Error, error)
				.SetProperty(f => f.ActualDurationSeconds, actualSeconds)
				.SetProperty(f => f.DestinationRootLabel, rootLabel)
				.SetProperty(f => f.DestinationRelativePath, destinationPath)
				.SetProperty(f => f.CompletedAt, now), ct)
			.ConfigureAwait(false);
		await this.NotifyJobAsync(file.QueueItemId, ct).ConfigureAwait(false);
	}

	private async Task NotifyJobAsync(Guid jobId, CancellationToken ct)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		var job = await ctx.EncodeQueueItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == jobId, ct).ConfigureAwait(false);
		if (job is not null)
		{
			await this.NotifyAsync(job, ct).ConfigureAwait(false);
		}
	}

	private Task NotifyAsync(EncodeQueueItem job, CancellationToken ct)
	{
		this._notifier.NotifyItemUpserted(job);
		return this._hubContext.Clients.All.SendAsync("QueueItemUpserted", job, ct);
	}
}
