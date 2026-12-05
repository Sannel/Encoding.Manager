using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Sannel.Encoding.Manager.Web.Features.Mcp.Dto;
using Sannel.Encoding.Manager.Web.Features.Mcp.Services;
using Sannel.Encoding.Manager.Web.Features.Queue.Dto;
using Sannel.Encoding.Manager.Web.Features.Queue.Services;
using Sannel.Encoding.Manager.Web.Features.Scan.Services;

namespace Sannel.Encoding.Manager.Web.Features.Mcp.Tools;

/// <summary>MCP tools that queue encodes and read the queue.</summary>
[McpServerToolType]
public class QueueTools
{
	private readonly McpQueueRequestBuilder _builder;
	private readonly IEncodeJobSubmissionService _submissionService;
	private readonly IEncodeQueueService _queueService;
	private readonly McpCaller _caller;

	public QueueTools(
		McpQueueRequestBuilder builder,
		IEncodeJobSubmissionService submissionService,
		IEncodeQueueService queueService,
		McpCaller caller)
	{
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
	[Description("Lists encode queue items in processing order with their status and progress, one page at a time. Each item says which runner is encoding it or last encoded it (runnerName) and, for failed items, why (lastError); get_logs with jobId = the item's id has the full logs.")]
	public async Task<IReadOnlyList<McpQueueItemSummary>> GetQueueAsync(
		[Description("Include items that were cleared from the queue view.")] bool includeArchived = false,
		[Description("Number of items to skip (for paging).")] int skip = 0,
		[Description("Maximum number of items to return (1-200).")] int take = 50,
		CancellationToken ct = default)
	{
		var items = await this._queueService.GetPagedItemsAsync(Math.Max(0, skip), Math.Clamp(take, 1, 200), includeArchived, ct);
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
		}).ToList();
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
