using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sannel.Encoding.Manager.HandBrake;
using Sannel.Encoding.Manager.Web.Features.Data;
using Sannel.Encoding.Manager.Web.Features.Filesystem.Services;
using Sannel.Encoding.Manager.Web.Features.Interlace.Services;
using Sannel.Encoding.Manager.Web.Features.Queue.Dto;
using Sannel.Encoding.Manager.Web.Features.Queue.Entities;

namespace Sannel.Encoding.Manager.Web.Features.Verification.Services;

/// <inheritdoc />
public sealed class SourceLengthService : ISourceLengthService
{
	/// <summary>Reading a file's header is quick; anything longer means a hung share.</summary>
	private static readonly TimeSpan _headerTimeout = TimeSpan.FromMinutes(2);

	private readonly IDbContextFactory<AppDbContext> _dbFactory;
	private readonly IFilesystemService _filesystem;
	private readonly IProcessRunner _runner;
	private readonly IFfmpegLocator _locator;
	private readonly ILogger<SourceLengthService> _logger;

	public SourceLengthService(
		IDbContextFactory<AppDbContext> dbFactory,
		IFilesystemService filesystem,
		IProcessRunner runner,
		IFfmpegLocator locator,
		ILogger<SourceLengthService> logger)
	{
		this._dbFactory = dbFactory;
		this._filesystem = filesystem;
		this._runner = runner;
		this._locator = locator;
		this._logger = logger;
	}

	/// <inheritdoc />
	public async Task<double?> GetExpectedSecondsAsync(EncodeQueueItem job, int trackIndex, CancellationToken ct = default)
	{
		if (string.IsNullOrWhiteSpace(job.DiscRootLabel) || FindTrack(job.TracksJson, trackIndex) is not { } track)
		{
			return null;
		}

		string sourcePath;
		try
		{
			sourcePath = this._filesystem.ResolvePhysicalPath(job.DiscRootLabel, job.DiscPath);
			if (!string.IsNullOrWhiteSpace(track.SourceRelativePath))
			{
				// Same check as for the disc path: the file must stay inside the job's folder.
				string[] parts = [job.DiscPath.Replace('\\', '/').Trim('/'), track.SourceRelativePath.Replace('\\', '/').Trim('/')];
				var relative = string.Join('/', parts.Where(p => p.Length > 0));
				sourcePath = this._filesystem.ResolvePhysicalPath(job.DiscRootLabel, relative);
			}
		}
		catch (ArgumentException ex)
		{
			this._logger.LogInformation(
				"Job {JobId}: the source of track {TrackIndex} cannot be reached from the server ({Reason}).",
				job.Id, trackIndex, ex.Message);
			return null;
		}

		// A whole media file: read its length directly. A disc title, or a chapter range, needs the scan.
		var wholeFile = File.Exists(sourcePath) && track.StartChapter is null && track.EndChapter is null;
		var seconds = wholeFile
			? await this.ReadFileSecondsAsync(sourcePath, ct).ConfigureAwait(false)
			: await this.ReadScannedSecondsAsync(sourcePath, track, ct).ConfigureAwait(false);
		return seconds is > 0 ? seconds : null;
	}

	/// <summary>The track at <paramref name="trackIndex"/> of a job's track list; null when there is none.</summary>
	internal static EncodeTrackConfig? FindTrack(string tracksJson, int trackIndex)
	{
		try
		{
			var tracks = JsonSerializer.Deserialize<List<EncodeTrackConfig>>(tracksJson);
			return tracks is not null && trackIndex >= 0 && trackIndex < tracks.Count ? tracks[trackIndex] : null;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	/// <summary>The length of a title (or chapter range) in a HandBrake scan; null when the title is not in it.</summary>
	internal static double? SecondsFromScan(string scanJson, EncodeTrackConfig track, bool isFile)
	{
		var titles = HandBrakeParser.ParseScan(scanJson);
		var title = titles.FirstOrDefault(t => t.TitleNumber == track.TitleNumber)
			// A media file has one title, whatever number the track carries.
			?? (isFile && titles.Count == 1 ? titles[0] : null);
		return title is null ? null : ExpectedDuration.Seconds(title, track.StartChapter, track.EndChapter);
	}

	private async Task<double?> ReadFileSecondsAsync(string filePath, CancellationToken ct)
	{
		var ffmpeg = await this._locator.GetAsync(ct).ConfigureAwait(false);
		if (!ffmpeg.IsAvailable)
		{
			return null;
		}

		using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
		timeout.CancelAfter(_headerTimeout);
		try
		{
			// ffmpeg prints the input's duration while failing for lack of an output: no ffprobe needed.
			var header = await this._runner
				.RunAsync(ffmpeg.FileName, ["-hide_banner", "-nostdin", "-i", filePath], timeout.Token)
				.ConfigureAwait(false);
			return IdetParser.ParseDuration(header.StandardError)?.TotalSeconds;
		}
		catch (OperationCanceledException) when (!ct.IsCancellationRequested)
		{
			return null;
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			this._logger.LogWarning(ex, "The length of a source file could not be read with ffmpeg");
			return null;
		}
	}

	/// <summary>
	/// From the server's own scan of the source (stored when the disc was scanned to queue the job). The stored scan
	/// is used whatever its age: a ripped disc does not change.
	/// </summary>
	private async Task<double?> ReadScannedSecondsAsync(string sourcePath, EncodeTrackConfig track, CancellationToken ct)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		var trimmed = sourcePath.TrimEnd('/', '\\');
		var scanJson = await ctx.DiscScanCache
			.AsNoTracking()
			.Where(c => c.InputPath == sourcePath || c.InputPath == trimmed)
			.Select(c => c.ScanJson)
			.FirstOrDefaultAsync(ct)
			.ConfigureAwait(false);
		return string.IsNullOrWhiteSpace(scanJson) ? null : SecondsFromScan(scanJson, track, File.Exists(sourcePath));
	}
}
