using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Sannel.Encoding.Manager.Web.Features.Data;
using Sannel.Encoding.Manager.Web.Features.Queue.Dto;
using Sannel.Encoding.Manager.Web.Features.Queue.Hubs;
using Sannel.Encoding.Manager.Web.Features.Queue.Services;
using Sannel.Encoding.Manager.Web.Features.Runner.Dto;
using Sannel.Encoding.Manager.Web.Features.Verification.Services;

namespace Sannel.Encoding.Manager.Web.Features.Runner.Services;

/// <inheritdoc />
public class RunnerJobService : IRunnerJobService
{
	private readonly IDbContextFactory<AppDbContext> _dbFactory;
	private readonly ILogger<RunnerJobService> _logger;
	private readonly IHubContext<QueueHub> _hubContext;
	private readonly QueueChangeNotifier _notifier;
	private readonly IDataProtector _protector;

	public RunnerJobService(
		IDbContextFactory<AppDbContext> dbFactory,
		ILogger<RunnerJobService> logger,
		IHubContext<QueueHub> hubContext,
		QueueChangeNotifier notifier,
		IDataProtectionProvider dpProvider)
	{
		_dbFactory = dbFactory;
		_logger = logger;
		_hubContext = hubContext;
		_notifier = notifier;
		_protector = dpProvider.CreateProtector("Jellyfin.Credentials");
	}

	/// <inheritdoc />
	public async Task HeartbeatAsync(Guid runnerId, CancellationToken ct = default)
	{
		await using var ctx = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);

		var runner = await ctx.Runners
			.FirstOrDefaultAsync(r => r.Id == runnerId, ct)
			.ConfigureAwait(false);

		if (runner is not null)
		{
			runner.LastSeenAt = DateTimeOffset.UtcNow;
			await ctx.SaveChangesAsync(ct).ConfigureAwait(false);
		}
	}

	/// <inheritdoc />
	public async Task<bool> IsEnabledAsync(Guid runnerId, CancellationToken ct = default)
	{
		await using var ctx = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);

		var runner = await ctx.Runners
			.AsNoTracking()
			.FirstOrDefaultAsync(r => r.Id == runnerId, ct)
			.ConfigureAwait(false);

		return runner?.IsEnabled ?? false;
	}

	/// <inheritdoc />
	public async Task<JobOwnership> GetJobOwnershipAsync(Guid jobId, string runnerName, CancellationToken ct = default)
	{
		await using var ctx = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);

		var owner = await ctx.EncodeQueueItems
			.AsNoTracking()
			.Where(i => i.Id == jobId)
			.Select(i => new { i.RunnerName, i.Status })
			.FirstOrDefaultAsync(ct)
			.ConfigureAwait(false);

		if (owner is null)
		{
			return JobOwnership.NotFound;
		}

		// A queued job keeps the name of the runner that last encoded it (for display), but belongs to no runner
		// until one claims it.
		return string.Equals(owner.RunnerName, runnerName, StringComparison.Ordinal)
				&& !string.Equals(owner.Status, "Queued", StringComparison.OrdinalIgnoreCase)
			? JobOwnership.Owned
			: JobOwnership.OtherRunner;
	}

	/// <inheritdoc />
	public async Task<bool> IsCancelRequestedAsync(string runnerName, Guid jobId, CancellationToken ct = default)
	{
		await using var ctx = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);

		var runner = await ctx.Runners
			.AsNoTracking()
			.FirstOrDefaultAsync(r => r.Name == runnerName, ct)
			.ConfigureAwait(false);

		if (runner is null || runner.CurrentJobId != jobId)
		{
			return false;
		}

		var item = await ctx.EncodeQueueItems
			.AsNoTracking()
			.FirstOrDefaultAsync(i => i.Id == jobId && i.RunnerName == runnerName, ct)
			.ConfigureAwait(false);

		if (item is null)
		{
			// The runner is still working on a job that was deleted from the queue: tell it to stop.
			return true;
		}

		return string.Equals(item.Status, "CancelRequested", StringComparison.OrdinalIgnoreCase)
			|| string.Equals(item.Status, "Canceled", StringComparison.OrdinalIgnoreCase);
	}

	/// <inheritdoc />
	public async Task<ClaimedJobResponse?> ClaimNextJobAsync(string runnerName, CancellationToken ct = default)
	{
		await using var ctx = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);

		// A disabled (or deleted) runner never gets work, whatever it believes about itself.
		var runnerEnabled = await ctx.Runners
			.AsNoTracking()
			.AnyAsync(r => r.Name == runnerName && r.IsEnabled, ct)
			.ConfigureAwait(false);
		if (!runnerEnabled)
		{
			return null;
		}

		// Atomic claim: update the first Queued item to Encoding in a single UPDATE ... WHERE
		var now = DateTimeOffset.UtcNow;
		var nextItem = await ctx.EncodeQueueItems
			// Verify-only jobs have nothing to encode.
			.Where(i => i.Status == "Queued" && i.Mode != OutputVerificationService.ImportMode)
			.OrderBy(i => i.SortOrder)
			.FirstOrDefaultAsync(ct)
			.ConfigureAwait(false);

		if (nextItem is null)
		{
			return null;
		}

		// A runner works on one job at a time, so any job still active under its name was abandoned
		// (e.g. the runner crashed or restarted mid-encode). Fail those before starting the new one.
		var abandoned = await ctx.EncodeQueueItems
			.Where(i => i.RunnerName == runnerName
				&& i.Id != nextItem.Id
				&& (i.Status == "Encoding" || i.Status == "CancelRequested"))
			.ToListAsync(ct)
			.ConfigureAwait(false);
		foreach (var item in abandoned)
		{
			_logger.LogWarning(
				"Job {JobId} was still {Status} on runner {RunnerName} when it started job {NewJobId}; marking it Failed.",
				item.Id, item.Status, runnerName, nextItem.Id);
			item.Status = "Failed";
			item.LastError = $"Abandoned: runner {runnerName} started another job (it probably restarted mid-encode).";
			item.CompletedAt = now;
			item.ProgressPercent = null;
			item.CurrentTrackProgressPercent = null;
		}

		// Optimistic update: set status to Encoding
		nextItem.Status = "Encoding";
		nextItem.RunnerName = runnerName;
		nextItem.StartedAt = now;
		nextItem.CompletedAt = null;
		nextItem.LastError = null;

		// Update runner's current job
		var runner = await ctx.Runners
			.FirstOrDefaultAsync(r => r.Name == runnerName, ct)
			.ConfigureAwait(false);
		if (runner is not null)
		{
			runner.CurrentJobId = nextItem.Id;
			runner.LastSeenAt = now;
		}

		await ctx.SaveChangesAsync(ct).ConfigureAwait(false);
		foreach (var item in abandoned)
		{
			await NotifyQueueItemUpsertedAsync(item, ct).ConfigureAwait(false);
		}

		await NotifyQueueItemUpsertedAsync(nextItem, ct).ConfigureAwait(false);

		// Build preset map from tracks
		var presetMap = await BuildPresetMapAsync(ctx, nextItem.TracksJson, ct).ConfigureAwait(false);

		// Load settings for languages and template
		var settings = await ctx.AppSettings
			.FirstOrDefaultAsync(ct)
			.ConfigureAwait(false)
			?? new Sannel.Encoding.Manager.Web.Features.Settings.Entities.AppSettings();

		var isMovieJob = (nextItem.TvdbId ?? 0) == 0;
		var selectedTemplate = isMovieJob
			? settings.MovieTrackDestinationTemplate
			: settings.TrackDestinationTemplate;

		if (string.IsNullOrWhiteSpace(selectedTemplate))
		{
			selectedTemplate = isMovieJob
				? Sannel.Encoding.Manager.Web.Features.Settings.Entities.AppSettings.DefaultMovieTrackDestinationTemplate
				: "{TVDBShow}/Season {SeasonNumber}/{EpisodeName}";
		}

		var jellyfinUploadInfo = await BuildJellyfinUploadInfoAsync(ctx, nextItem, ct).ConfigureAwait(false);

		return new ClaimedJobResponse
		{
			JobId = nextItem.Id,
			DiscPath = nextItem.DiscPath,
			DiscRootLabel = nextItem.DiscRootLabel,
			Mode = nextItem.Mode,
			TvdbShowName = nextItem.TvdbShowName,
			TvdbId = nextItem.TvdbId,
			ImdbId = isMovieJob ? nextItem.ImdbId : null,
			AudioDefault = nextItem.AudioDefault,
			TracksJson = nextItem.TracksJson,
			OnlyTrackIndexes = ParseRetryTrackIndexes(nextItem.RetryTrackIndexesJson),
			PresetMap = presetMap,
			TrackDestinationTemplate = selectedTemplate,
			TrackDestinationRoot = settings.TrackDestinationRoot,
			AudioLanguages = settings.AudioLanguages
				.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
			SubtitleLanguages = settings.SubtitleLanguages
				.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
			JellyfinDownloadUrl = await BuildJellyfinDownloadUrlAsync(ctx, nextItem, ct).ConfigureAwait(false),
			JellyfinApiKey = await GetDecryptedJellyfinApiKeyAsync(ctx, nextItem, ct).ConfigureAwait(false),
			JellyfinSftpHost = jellyfinUploadInfo?.Host,
			JellyfinSftpPort = jellyfinUploadInfo?.Port,
			JellyfinSftpUsername = jellyfinUploadInfo?.Username,
			JellyfinSftpPassword = jellyfinUploadInfo?.Password,
			JellyfinSftpRemotePath = jellyfinUploadInfo?.RemotePath
		};
	}

	/// <inheritdoc />
	public async Task<bool> UpdateJobStatusAsync(Guid jobId, string status, int? progressPercent, int? currentTrackProgressPercent, string? error, string? encodingCommand = null, CancellationToken ct = default)
	{
		await using var ctx = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);

		var item = await ctx.EncodeQueueItems
			.FirstOrDefaultAsync(i => i.Id == jobId, ct)
			.ConfigureAwait(false);

		if (item is null)
		{
			return false;
		}

		switch (status)
		{
			case "Encoding":
				item.ProgressPercent = progressPercent;
				item.CurrentTrackProgressPercent = currentTrackProgressPercent;
				if (!string.IsNullOrEmpty(encodingCommand))
				{
					AppendEncodingCommand(item, encodingCommand);
				}
				break;

			case "Finished":
				// Files the runner reported for verification still have to be checked and moved; the verification
				// worker settles the job (Finished, queued again for the bad tracks, or Failed) once they are done.
				if (await ctx.EncodeOutputFiles.AnyAsync(f => f.QueueItemId == jobId, ct).ConfigureAwait(false))
				{
					item.Status = "Verifying";
				}
				else
				{
					item.Status = "Finished";
					item.CompletedAt = DateTimeOffset.UtcNow;
					item.RetryTrackIndexesJson = null;
				}

				item.ProgressPercent = null;
				item.CurrentTrackProgressPercent = null;
				// Clear runner's current job
				await ClearRunnerCurrentJobAsync(ctx, item.RunnerName, ct).ConfigureAwait(false);
				break;

			case "Failed":
				item.Status = "Failed";
				item.CompletedAt = DateTimeOffset.UtcNow;
				item.ProgressPercent = null;
				item.CurrentTrackProgressPercent = null;
				item.LastError = TruncateError(error);
				_logger.LogError("Job {JobId} failed on runner {RunnerName}: {Error}", jobId, item.RunnerName, error);
				// Clear runner's current job
				await ClearRunnerCurrentJobAsync(ctx, item.RunnerName, ct).ConfigureAwait(false);
				break;

			case "Canceled":
				item.Status = "Canceled";
				item.CompletedAt = DateTimeOffset.UtcNow;
				item.ProgressPercent = null;
				item.CurrentTrackProgressPercent = null;
				_logger.LogInformation("Job {JobId} canceled on runner {RunnerName}.", jobId, item.RunnerName);
				await ClearRunnerCurrentJobAsync(ctx, item.RunnerName, ct).ConfigureAwait(false);
				break;

			default:
				_logger.LogWarning("Unknown status '{Status}' for job {JobId}", status, jobId);
				return false;
		}

		await ctx.SaveChangesAsync(ct).ConfigureAwait(false);
		await NotifyQueueItemUpsertedAsync(item, ct).ConfigureAwait(false);
		return true;
	}

	private Task NotifyQueueItemUpsertedAsync(Queue.Entities.EncodeQueueItem item, CancellationToken ct)
	{
		_notifier.NotifyItemUpserted(item);
		return _hubContext.Clients.All.SendAsync("QueueItemUpserted", item, ct);
	}

	/// <summary>The track indexes to encode again, or null for every track (also when the stored value is unreadable).</summary>
	internal static int[]? ParseRetryTrackIndexes(string? json)
	{
		if (string.IsNullOrWhiteSpace(json))
		{
			return null;
		}

		try
		{
			return JsonSerializer.Deserialize<int[]>(json) is { Length: > 0 } indexes ? indexes : null;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	private static void AppendEncodingCommand(Queue.Entities.EncodeQueueItem item, string command)
	{
		var commands = !string.IsNullOrEmpty(item.EncodingCommandsJson)
			? JsonSerializer.Deserialize<List<string>>(item.EncodingCommandsJson) ?? []
			: [];
		commands.Add(command);
		item.EncodingCommandsJson = JsonSerializer.Serialize(commands);
	}

	private static async Task ClearRunnerCurrentJobAsync(AppDbContext ctx, string? runnerName, CancellationToken ct)
	{
		if (string.IsNullOrEmpty(runnerName))
		{
			return;
		}

		var runner = await ctx.Runners
			.FirstOrDefaultAsync(r => r.Name == runnerName, ct)
			.ConfigureAwait(false);

		if (runner is not null)
		{
			runner.CurrentJobId = null;
		}
	}

	private static async Task<Dictionary<string, PresetLocation>> BuildPresetMapAsync(
		AppDbContext ctx, string tracksJson, CancellationToken ct)
	{
		Dictionary<string, PresetLocation> presetMap = [with(StringComparer.OrdinalIgnoreCase)];

		var tracks = JsonSerializer.Deserialize<List<EncodeTrackConfig>>(tracksJson);
		if (tracks is null)
		{
			return presetMap;
		}

		var presetLabels = tracks
			.Where(t => !string.IsNullOrEmpty(t.PresetLabel))
			.Select(t => t.PresetLabel!)
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.ToList();

		if (presetLabels.Count == 0)
		{
			return presetMap;
		}

		var presets = await ctx.EncodingPresets
			.AsNoTracking()
			.Where(p => presetLabels.Contains(p.Label))
			.ToListAsync(ct)
			.ConfigureAwait(false);

		foreach (var preset in presets)
		{
			presetMap[preset.Label] = new PresetLocation
			{
				PresetName = preset.PresetName,
				RootLabel = preset.RootLabel,
				RelativePath = preset.RelativePath
			};
		}

		return presetMap;
	}

	private async Task<string?> BuildJellyfinDownloadUrlAsync(
		AppDbContext ctx, Queue.Entities.EncodeQueueItem item, CancellationToken ct)
	{
		if (item.JellyfinSourceServerId is null || string.IsNullOrEmpty(item.JellyfinSourceItemId))
		{
			return null;
		}

		var server = await ctx.JellyfinServers
			.AsNoTracking()
			.FirstOrDefaultAsync(s => s.Id == item.JellyfinSourceServerId, ct)
			.ConfigureAwait(false);

		if (server is null)
		{
			return null;
		}

		return $"{server.BaseUrl.TrimEnd('/')}/Items/{item.JellyfinSourceItemId}/Download";
	}

	private async Task<string?> GetDecryptedJellyfinApiKeyAsync(
		AppDbContext ctx, Queue.Entities.EncodeQueueItem item, CancellationToken ct)
	{
		if (item.JellyfinSourceServerId is null)
		{
			return null;
		}

		var server = await ctx.JellyfinServers
			.AsNoTracking()
			.FirstOrDefaultAsync(s => s.Id == item.JellyfinSourceServerId, ct)
			.ConfigureAwait(false);

		if (server is null)
		{
			return null;
		}

		return _protector.Unprotect(server.ApiKey);
	}

	private async Task<JellyfinRunnerUploadInfo?> BuildJellyfinUploadInfoAsync(
		AppDbContext ctx,
		Queue.Entities.EncodeQueueItem item,
		CancellationToken ct)
	{
		if (item.JellyfinDestServerId is null
			|| item.JellyfinDestRootId is null
			|| string.IsNullOrWhiteSpace(item.JellyfinDestRelativePath))
		{
			return null;
		}

		var destServer = await ctx.JellyfinServers
			.AsNoTracking()
			.FirstOrDefaultAsync(s => s.Id == item.JellyfinDestServerId, ct)
			.ConfigureAwait(false);

		if (destServer is null)
		{
			return null;
		}

		var destRoot = await ctx.JellyfinDestinationRoots
			.AsNoTracking()
			.FirstOrDefaultAsync(r => r.Id == item.JellyfinDestRootId, ct)
			.ConfigureAwait(false);

		if (destRoot is null)
		{
			return null;
		}

		string? host;
		if (!string.IsNullOrWhiteSpace(destServer.SftpHost))
		{
			host = destServer.SftpHost;
		}
		else if (Uri.TryCreate(destServer.BaseUrl, UriKind.Absolute, out var baseUri))
		{
			host = baseUri.Host;
		}
		else
		{
			host = null;
		}

		var encryptedPassword = destServer.SftpPassword;
		var password = string.IsNullOrWhiteSpace(encryptedPassword)
			? null
			: _protector.Unprotect(encryptedPassword);

		var remotePath = $"{destRoot.RootPath.TrimEnd('/')}/{item.JellyfinDestRelativePath.TrimStart('/')}"
			.Replace('\\', '/');

		return new JellyfinRunnerUploadInfo
		{
			Host = host,
			Port = destServer.SftpPort <= 0 ? 22 : destServer.SftpPort,
			Username = destServer.SftpUsername,
			Password = password,
			RemotePath = remotePath
		};
	}

	/// <summary>Longest failure reason kept on a queue item; the full text is in the logs.</summary>
	internal const int MaxErrorLength = 4000;

	internal static string? TruncateError(string? error) =>
		string.IsNullOrWhiteSpace(error)
			? null
			: error.Length <= MaxErrorLength ? error : string.Concat(error.AsSpan(0, MaxErrorLength - 1), "…");

	private sealed class JellyfinRunnerUploadInfo
	{
		public string? Host { get; init; }
		public int Port { get; init; }
		public string? Username { get; init; }
		public string? Password { get; init; }
		public string RemotePath { get; init; } = string.Empty;
	}
}
