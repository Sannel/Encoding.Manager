using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Sannel.Encoding.Manager.Web.Features.Mcp.Dto;
using Sannel.Encoding.Manager.Web.Features.Mcp.Services;
using Sannel.Encoding.Manager.Web.Features.Queue.Dto;
using Sannel.Encoding.Manager.Web.Features.Queue.Services;
using Sannel.Encoding.Manager.Web.Features.Scan.Services;
using Sannel.Encoding.Manager.Web.Features.Verification.Dto;
using Sannel.Encoding.Manager.Web.Features.Verification.Services;

namespace Sannel.Encoding.Manager.Web.Features.Mcp.Tools;

/// <summary>MCP tools that queue encodes and read the queue.</summary>
[McpServerToolType]
public class QueueTools
{
	private readonly McpQueueRequestBuilder _builder;
	private readonly IEncodeJobSubmissionService _submissionService;
	private readonly IEncodeQueueService _queueService;
	private readonly McpCaller _caller;
	private readonly IOutputVerificationService _verification;
	private readonly IPresetService _presetService;

	public QueueTools(
		McpQueueRequestBuilder builder,
		IEncodeJobSubmissionService submissionService,
		IEncodeQueueService queueService,
		McpCaller caller,
		IOutputVerificationService verification,
		IPresetService presetService)
	{
		this._verification = verification;
		this._presetService = presetService;
		this._builder = builder;
		this._submissionService = submissionService;
		this._queueService = queueService;
		this._caller = caller;
	}

	[McpServerTool(Name = "queue_encode_job", Destructive = false)]
	[Description("""
		Adds one encode job to the queue, exactly like the Scan page's "Add to Queue".
		selection "disc": path = disc folder; mode "Titles" (one track per titleNumber) or "Chapters" (each track = titleNumber + startChapter..endChapter). The disc must have been scanned with scan_disc.
		selection "folder": path = media folder; each track's sourceRelativePath comes from list_folder_media_files.
		selection "file": path = the media file; exactly one track.
		name (optional): a short display name the queue shows instead of the folder or file name. Set it so people can tell jobs apart, e.g. "The Addams Family (1991)", "Addams Family Values (1993)", "Red Dwarf: Back to Earth (disc 1)". Up to 200 characters.
		TV: set tvdbSeriesId and each track's seasonNumber/episodeNumber, outputName = episode name. Do not set imdbId on TV jobs.
		Movies: set movieYear, imdbId (the "tt…" id from omdb_search_movie / omdb_search_movies / omdb_get_movie) and each track's resolution; outputName = movie title (extras: their own name). The output folder becomes "Title (Year) [imdbid-tt…]" with files "Title (Year) - 1080p.mkv", so Jellyfin identifies the exact movie; extras in the same job go into that folder.
		Presets: the job-level presetLabel applies to every track without its own; set tracks[].presetLabel to that title's / file's recommendedPreset (from scan_disc or list_folder_media_files) when sources differ, e.g. a progressive feature with interlaced extras in one job. The server never picks a preset you did not name.
		Tracks with a blank outputName are skipped. All validation problems are reported at once and nothing is queued until the request is valid.
		""")]
	public async Task<McpQueueEncodeResult> QueueEncodeJobAsync(
		[Description("The job to queue.")] McpQueueEncodeRequest request,
		CancellationToken ct)
	{
		var (submission, errors) = await this._builder.BuildAsync(request, this._caller.DisplayName, this._caller.ObjectId, ct);
		if (submission is null)
		{
			throw new McpException("The job was not queued:\n- " + string.Join("\n- ", errors));
		}

		var result = await this._submissionService.SubmitAsync(submission, ct);
		if (!result.Accepted || result.QueueItemId is not { } id)
		{
			throw new McpException(result.RejectionReason ?? "The job was not queued.");
		}

		return new McpQueueEncodeResult
		{
			QueueItemId = id,
			TrackCount = result.TrackCount,
			SkippedTracks = result.SkippedTrackCount,
		};
	}

	[McpServerTool(Name = "move_queue_item_to_next", Destructive = false, Idempotent = true)]
	[Description("""
		Moves a queued encode job ahead of every other queued job, so it is the next one a runner picks up.
		Jobs already encoding keep running. Only items with status "Queued" can be moved; get queueItemId from get_queue
		(id) or queue_encode_job. Returns status "Moved", or "AlreadyNext" when it was already next.
		""")]
	public async Task<McpMoveQueueItemResult> MoveQueueItemToNextAsync(
		[Description("The queue item id (get_queue id, or queue_encode_job queueItemId).")] Guid queueItemId,
		CancellationToken ct)
	{
		var result = await this._queueService.MoveToNextAsync(queueItemId, ct);
		return result switch
		{
			MoveToNextResult.Moved or MoveToNextResult.AlreadyNext => new McpMoveQueueItemResult
			{
				QueueItemId = queueItemId,
				Status = result.ToString(),
			},
			MoveToNextResult.NotFound => throw new McpException($"No queue item has id {queueItemId}."),
			_ => throw new McpException("Only queued items can be moved; this one is encoding, finished, failed, canceled or cleared."),
		};
	}

	[McpServerTool(Name = "get_queue", ReadOnly = true, Idempotent = true)]
	[Description("Lists encode queue items in processing order with their status and progress, one page at a time. Each item says which runner is encoding it or last encoded it (runnerName) and, for failed items, why (lastError); get_logs with jobId = the item's id has the full logs. When output verification is on, status \"Verifying\" means the encode is done and the server is checking the files, and outputFiles lists each file's state.")]
	public async Task<IReadOnlyList<McpQueueItemSummary>> GetQueueAsync(
		[Description("Include items that were cleared from the queue view.")] bool includeArchived = false,
		[Description("Number of items to skip (for paging).")] int skip = 0,
		[Description("Maximum number of items to return (1-200).")] int take = 50,
		CancellationToken ct = default)
	{
		var items = await this._queueService.GetPagedItemsAsync(Math.Max(0, skip), Math.Clamp(take, 1, 200), includeArchived, ct);
		var files = await this._verification.GetFilesAsync(items.Select(i => i.Id).ToList(), ct);
		return items.Select(i => new McpQueueItemSummary
		{
			Id = i.Id,
			Name = i.Name,
			RootLabel = i.DiscRootLabel,
			DiscPath = i.DiscPath,
			Mode = i.Mode,
			Status = i.Status,
			ProgressPercent = i.ProgressPercent,
			TrackCount = CountTracks(i.TracksJson),
			TvdbShowName = i.TvdbShowName,
			ImdbId = i.ImdbId,
			CreatedAt = i.CreatedAt,
			CreatedBy = i.CreatedBy,
			CreatedVia = i.CreatedVia,
			RunnerName = i.RunnerName,
			StartedAt = i.StartedAt,
			CompletedAt = i.CompletedAt,
			LastError = i.LastError,
			LibraryCategory = i.LibraryCategory,
			HoldOutputs = i.HoldOutputs,
			VerifyAttempt = i.VerifyAttempt,
			OutputFiles = files.TryGetValue(i.Id, out var jobFiles)
				? jobFiles.Select(f => new McpOutputFileSummary
				{
					TrackIndex = f.TrackIndex,
					Angle = f.Angle,
					RelativePath = f.RelativePath,
					DestinationRoot = f.DestinationRootLabel,
					DestinationPath = f.DestinationRelativePath,
					Status = f.Status,
					ExpectedDurationSeconds = f.ExpectedDurationSeconds > 0 ? f.ExpectedDurationSeconds : null,
					ActualDurationSeconds = f.ActualDurationSeconds,
					Error = f.Error,
					Attempt = f.Attempt,
				}).ToList()
				: null,
		}).ToList();
	}

	[McpServerTool(Name = "requeue_job", Destructive = false)]
	[Description("""
		Queues a failed or canceled encode job again from the start, like the queue page's "Requeue": every track is
		encoded again and its earlier verification results are discarded. The job goes to the end of the queue.
		Use it after fixing the cause in lastError (e.g. a runner that could not reach the input path). For a job whose
		only problem is files that failed verification, requeue_bad_tracks re-encodes just those files instead.
		""")]
	public async Task<McpRequeueBadTracksResult> RequeueJobAsync(
		[Description("The queue item id (get_queue id).")] Guid queueItemId,
		CancellationToken ct)
	{
		var item = await this._queueService.GetItemAsync(queueItemId, ct)
			?? throw new McpException($"No queue item has id {queueItemId}.");
		if (item.Status is not ("Failed" or "Canceled"))
		{
			throw new McpException($"Only a failed or canceled job can be requeued; this one is {item.Status}.");
		}

		if (OutputVerificationService.IsImport(item))
		{
			throw new McpException("This is a verify-only job (queue_verification): it has nothing to encode. Use verify_outputs_again to check its rejected files again.");
		}

		if (!await this._queueService.ResetToQueuedAsync(queueItemId, ct))
		{
			throw new McpException("The job could not be requeued; its status changed.");
		}

		return new McpRequeueBadTracksResult { QueueItemId = queueItemId, Status = "Queued" };
	}

	[McpServerTool(Name = "move_queue_item", Destructive = false)]
	[Description("""
		Moves a queued encode job, like the queue page's up/down arrows and drag and drop. direction "up" or "down" swaps
		it with the nearest queued job; position puts it at that 0-based place in get_queue's list (without cleared
		items). It cannot move ahead of jobs that are already being worked on. Only "Queued" jobs can be moved.
		To make a job the very next one, move_queue_item_to_next is simpler.
		""")]
	public async Task<McpRequeueBadTracksResult> MoveQueueItemAsync(
		[Description("The queue item id (get_queue id).")] Guid queueItemId,
		[Description("\"up\" or \"down\". Leave out when position is given.")] string? direction = null,
		[Description("0-based position in the queue. Leave out when direction is given.")] int? position = null,
		CancellationToken ct = default)
	{
		bool moved;
		if (position is { } index)
		{
			if (direction is not null)
			{
				throw new McpException("Give either direction or position, not both.");
			}

			moved = await this._queueService.MoveToIndexAsync(queueItemId, Math.Max(0, index), ct);
		}
		else
		{
			var dir = direction?.Trim().ToLowerInvariant() switch
			{
				"up" => MoveDirection.Up,
				"down" => MoveDirection.Down,
				_ => throw new McpException("direction must be \"up\" or \"down\" (or give position)."),
			};
			moved = await this._queueService.MoveItemAsync(queueItemId, dir, ct);
		}

		if (!moved)
		{
			throw new McpException("The job was not moved: only a queued job can be moved, and not past the end of the queued jobs.");
		}

		return new McpRequeueBadTracksResult { QueueItemId = queueItemId, Status = "Moved" };
	}

	[McpServerTool(Name = "update_queue_item", Destructive = false, Idempotent = true)]
	[Description("""
		Changes a job's display name and presets, like Save in the queue item dialog. name: the new name (empty string
		clears it; leave out to keep it). presetLabel: applied to every track (like "Apply to all"). trackPresets: the
		preset of single tracks by their 0-based index in the job. Preset labels come from list_presets. A job that is
		being encoded keeps the presets it started with.
		""")]
	public async Task<McpRequeueBadTracksResult> UpdateQueueItemAsync(
		[Description("The queue item id (get_queue id).")] Guid queueItemId,
		[Description("New display name; empty clears it; leave out to keep it.")] string? name = null,
		[Description("Preset label for every track.")] string? presetLabel = null,
		[Description("Preset label per track: [{ trackIndex, presetLabel }].")] IReadOnlyList<McpTrackPreset>? trackPresets = null,
		CancellationToken ct = default)
	{
		var item = await this._queueService.GetItemAsync(queueItemId, ct)
			?? throw new McpException($"No queue item has id {queueItemId}.");
		if (name is null && presetLabel is null && (trackPresets is null || trackPresets.Count == 0))
		{
			throw new McpException("Nothing to change: give name, presetLabel or trackPresets.");
		}

		if (presetLabel is not null || trackPresets is { Count: > 0 })
		{
			var labels = (await this._presetService.GetPresetsAsync(ct)).Select(p => p.Label).ToHashSet(StringComparer.Ordinal);
			var asked = (trackPresets ?? []).Select(t => t.PresetLabel).Append(presetLabel).OfType<string>();
			var unknown = asked.Where(l => !labels.Contains(l)).Distinct().ToList();
			if (unknown.Count > 0)
			{
				throw new McpException($"Unknown preset(s): {string.Join(", ", unknown)}. Presets: {string.Join(", ", labels)}.");
			}

			var tracks = JsonSerializer.Deserialize<List<EncodeTrackConfig>>(item.TracksJson) ?? [];
			var bad = (trackPresets ?? []).Where(t => t.TrackIndex < 0 || t.TrackIndex >= tracks.Count).Select(t => t.TrackIndex).ToList();
			if (bad.Count > 0)
			{
				throw new McpException($"Track index(es) {string.Join(", ", bad)} out of range; the job has {tracks.Count} track(s) (0-{tracks.Count - 1}).");
			}

			if (presetLabel is not null)
			{
				tracks.ForEach(t => t.PresetLabel = presetLabel);
			}

			foreach (var t in trackPresets ?? [])
			{
				tracks[t.TrackIndex].PresetLabel = t.PresetLabel;
			}

			await this._queueService.UpdateTracksAsync(queueItemId, tracks, ct);
		}

		if (name is not null)
		{
			await this._queueService.UpdateNameAsync(queueItemId, name, ct);
		}

		return new McpRequeueBadTracksResult { QueueItemId = queueItemId, Status = "Updated" };
	}

	[McpServerTool(Name = "cancel_encoding", Destructive = true)]
	[Description("""
		Stops a job that a runner is encoding, like the queue page's cancel button: the job becomes "CancelRequested" and
		then "Canceled" when the runner stops. Only "Encoding" jobs can be canceled; a queued job can be deleted instead.
		Confirm with the user first.
		""")]
	public async Task<McpRequeueBadTracksResult> CancelEncodingAsync(
		[Description("The queue item id (get_queue id).")] Guid queueItemId,
		CancellationToken ct)
	{
		if (!await this._queueService.CancelEncodingAsync(queueItemId, ct))
		{
			throw new McpException("Only a job that is encoding can be canceled.");
		}

		return new McpRequeueBadTracksResult { QueueItemId = queueItemId, Status = "CancelRequested" };
	}

	[McpServerTool(Name = "clear_finished", Destructive = false, Idempotent = true)]
	[Description("""
		Hides every "Finished" job from the queue view, like the queue page's "Clear finished". Nothing is deleted:
		get_queue with includeArchived=true still lists them. Returns how many were cleared.
		""")]
	public async Task<JsonObject> ClearFinishedAsync(CancellationToken ct) =>
		new() { ["Cleared"] = await this._queueService.ClearFinishedAsync(ct) };

	[McpServerTool(Name = "delete_queue_item", Destructive = true)]
	[Description("""
		Removes an encode job from the queue, like the queue page's delete button. Only the job is removed: its source
		and any files it already encoded are left where they are. Jobs a runner or the server is working on
		("Encoding", "Verifying", "CancelRequested") cannot be deleted. Confirm with the user before deleting.
		""")]
	public async Task<McpRequeueBadTracksResult> DeleteQueueItemAsync(
		[Description("The queue item id (get_queue id).")] Guid queueItemId,
		CancellationToken ct)
	{
		var item = await this._queueService.GetItemAsync(queueItemId, ct)
			?? throw new McpException($"No queue item has id {queueItemId}.");
		if (item.Status is not ("Queued" or "Failed" or "Canceled" or "Finished"))
		{
			throw new McpException($"A job that is {item.Status} cannot be deleted; cancel it first or wait for it to finish.");
		}

		await this._queueService.DeleteItemAsync(queueItemId, ct);
		return new McpRequeueBadTracksResult { QueueItemId = queueItemId, Status = "Deleted" };
	}

	[McpServerTool(Name = "requeue_bad_tracks", Destructive = false)]
	[Description("""
		Queues a failed encode job again to re-encode only the files that failed verification (outputFiles with status
		"Bad" or "CopyFailed" in get_queue); files already verified and moved are left alone. Only for items with status
		"Failed" that have such files. The server already retries bad files automatically a few times, so use this
		after fixing the cause (see lastError and get_logs).
		""")]
	public async Task<McpRequeueBadTracksResult> RequeueBadTracksAsync(
		[Description("The queue item id (get_queue id).")] Guid queueItemId,
		CancellationToken ct)
	{
		if (!await this._verification.RequeueBadTracksAsync(queueItemId, ct))
		{
			throw new McpException("Only a failed job with files that failed verification can be requeued this way.");
		}

		return new McpRequeueBadTracksResult { QueueItemId = queueItemId, Status = "Queued" };
	}

	[McpServerTool(Name = "verify_outputs_again", Destructive = false)]
	[Description("""
		Checks an encode job's rejected files again where they are, WITHOUT encoding: outputFiles with status "Bad" are
		verified again and "CopyFailed" ones are moved again, and the job returns to "Verifying". Use it when the
		rejection was wrong or its cause is fixed (a verification setting, a full or unmounted drive). Works on a
		"Failed" job, or on a "Queued" job that is waiting to re-encode its bad files and that no runner has started.
		""")]
	public async Task<McpRequeueBadTracksResult> VerifyOutputsAgainAsync(
		[Description("The queue item id (get_queue id).")] Guid queueItemId,
		CancellationToken ct)
	{
		if (!await this._verification.VerifyAgainAsync(queueItemId, ct))
		{
			throw new McpException("Only a failed job, or a queued job waiting to re-encode bad files, that has rejected files can be verified again.");
		}

		return new McpRequeueBadTracksResult { QueueItemId = queueItemId, Status = "Verifying" };
	}

	[McpServerTool(Name = "queue_verification", Destructive = false)]
	[Description("""
		Queues files that are already encoded and sitting in the output root (get_settings outputRoot, usually under the
		"tracks" folder) for verification WITHOUT encoding them: e.g. encodes whose job was deleted, or that were made
		before verification was turned on. A verify-only job (mode "Import") is created with one file per media file in
		the folder (subfolders included), or just the one file; each is checked with an ffmpeg error scan (there is no
		source to compare the length with) and moved into the library like any encode's. get_queue shows its progress.
		Give tvdbSeriesId for a show or imdbId for a movie (it is in the folder name: [tvdbid-…] / [imdbid-…]) so the
		server can pick the library folder, or libraryCategory to set it directly. Bad files are not re-encoded: the job
		fails and lists them. Confirm with the user before queuing.
		""")]
	public async Task<McpQueueVerificationResult> QueueVerificationAsync(
		[Description("Folder or media file relative to the output root, e.g. \"tracks/Dig (2026) [tvdbid-463422]\".")] string path,
		[Description("Short display name for the queue, e.g. \"Dig S01\". Defaults to the folder or file name.")] string? name = null,
		[Description("TVDB series id, for a show.")] int? tvdbSeriesId = null,
		[Description("IMDb id (\"tt…\"), for a movie.")] string? imdbId = null,
		[Description("\"Anime\", \"AnimeMovies\", \"Shows\" or \"Movies\" to skip detection.")] string? libraryCategory = null,
		[Description("true to keep the verified files in the output root (set_hold_outputs releases them).")] bool holdOutputs = false,
		CancellationToken ct = default)
	{
		var result = await this._verification.ImportAsync(
			new OutputImportRequest
			{
				RelativePath = path,
				Name = name,
				TvdbId = tvdbSeriesId,
				ImdbId = imdbId,
				LibraryCategory = libraryCategory,
				HoldOutputs = holdOutputs,
				CreatedBy = this._caller.DisplayName,
				CreatedByObjectId = this._caller.ObjectId,
				CreatedVia = "MCP",
			},
			ct);
		if (result.JobId is not { } jobId)
		{
			throw new McpException("Nothing was queued: " + result.Error);
		}

		return new McpQueueVerificationResult { QueueItemId = jobId, Files = result.Files };
	}

	[McpServerTool(Name = "set_library_category", Destructive = false, Idempotent = true)]
	[Description("""
		Sets which library folder an encode job's verified files are moved to: "Anime" (anime series), "AnimeMovies"
		(anime films), "Shows" (every other series) or "Movies" (every other film). The server detects this itself from
		TVDB / OMDb; use this only when get_queue shows outputFiles with status "AwaitingCategory" (it could not tell),
		or when the user says the detected libraryCategory is wrong. Files waiting for a category are then moved; files
		already moved stay where they are. Pass an empty category to have the server detect it again.
		""")]
	public async Task<McpSetLibraryCategoryResult> SetLibraryCategoryAsync(
		[Description("The queue item id (get_queue id).")] Guid queueItemId,
		[Description("\"Anime\", \"AnimeMovies\", \"Shows\" or \"Movies\"; empty to detect automatically.")] string? category,
		CancellationToken ct)
	{
		if (!await this._verification.SetCategoryAsync(queueItemId, category, ct))
		{
			throw new McpException($"No queue item has id {queueItemId}, or '{category}' is not one of Anime, AnimeMovies, Shows, Movies.");
		}

		return new McpSetLibraryCategoryResult
		{
			QueueItemId = queueItemId,
			LibraryCategory = Sannel.Encoding.Manager.Web.Features.Verification.Entities.LibraryCategory.Normalize(category),
		};
	}

	[McpServerTool(Name = "set_hold_outputs", Destructive = false, Idempotent = true)]
	[Description("""
		Flags an encode job to keep its verified files in the output root (the tracks folder) instead of moving them
		into the library. The files are still verified and bad ones are still re-encoded; good ones get status "Held"
		and the job finishes. Works on a job in any state, including one still queued. Pass hold = false to release:
		the held files are then moved into the library without being scanned again. Use it only when the user asks.
		""")]
	public async Task<McpSetHoldOutputsResult> SetHoldOutputsAsync(
		[Description("The queue item id (get_queue id).")] Guid queueItemId,
		[Description("true to keep verified files in the output root; false to move them into the library.")] bool hold,
		CancellationToken ct)
	{
		if (!await this._verification.SetHoldAsync(queueItemId, hold, ct))
		{
			throw new McpException($"No queue item has id {queueItemId}.");
		}

		return new McpSetHoldOutputsResult { QueueItemId = queueItemId, HoldOutputs = hold };
	}

	private static int CountTracks(string tracksJson)
	{
		try
		{
			return JsonSerializer.Deserialize<List<EncodeTrackConfig>>(tracksJson)?.Count ?? 0;
		}
		catch (JsonException)
		{
			return 0;
		}
	}
}
