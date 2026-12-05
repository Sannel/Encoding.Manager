using Microsoft.Extensions.Options;
using NSubstitute;
using Sannel.Encoding.Manager.HandBrake;
using Sannel.Encoding.Manager.Web.Features.Filesystem.Dto;
using Sannel.Encoding.Manager.Web.Features.Filesystem.Services;
using Sannel.Encoding.Manager.Web.Features.Mcp.Dto;
using Sannel.Encoding.Manager.Web.Features.Mcp.Options;
using Sannel.Encoding.Manager.Web.Features.Mcp.Services;
using Sannel.Encoding.Manager.Web.Features.Queue.Entities;
using Sannel.Encoding.Manager.Web.Features.Queue.Services;
using Sannel.Encoding.Manager.Web.Features.Scan.Dto;
using Sannel.Encoding.Manager.Web.Features.Scan.Services;
using Sannel.Encoding.Manager.Web.Features.Tvdb.Services;

namespace Sannel.Encoding.Manager.DiscMenu.Tests;

public sealed class McpQueueRequestBuilderTests : IDisposable
{
	private readonly string _root = Directory.CreateTempSubdirectory("mcp-queue-tests").FullName;
	private readonly IFilesystemService _filesystem = Substitute.For<IFilesystemService>();
	private readonly IBackgroundScanCoordinator _scans = Substitute.For<IBackgroundScanCoordinator>();
	private readonly IPresetService _presets = Substitute.For<IPresetService>();
	private readonly ITvdbService _tvdb = Substitute.For<ITvdbService>();
	private readonly McpQueueRequestBuilder _builder;

	public McpQueueRequestBuilderTests()
	{
		Directory.CreateDirectory(Path.Combine(this._root, "Show", "Season1"));
		File.WriteAllText(Path.Combine(this._root, "Show", "Season1", "ep1.mkv"), string.Empty);
		Directory.CreateDirectory(Path.Combine(this._root, "Disc", "VIDEO_TS"));

		this._filesystem.ResolvePhysicalPath("T", Arg.Any<string>())
			.Returns(c => Path.Combine(this._root, c.ArgAt<string>(1)));
		this._filesystem.GetMediaFilesRecursiveAsync("T", "Show", Arg.Any<CancellationToken>())
			.Returns([new FileEntryResponse { Name = "ep1.mkv", RelativePath = "Season1/ep1.mkv", SizeBytes = 1 }]);
		this._presets.GetPresetsAsync(Arg.Any<CancellationToken>())
			.Returns([new EncodingPreset { Label = "1080p", PresetName = "Fast 1080p30" }]);
		this._scans.GetStatus("T", "Disc").Returns(new ScanJobStatus
		{
			State = BackgroundJobState.Completed,
			PhysicalPath = "x",
			StartedAt = DateTimeOffset.UtcNow,
			Result = new HandBrakeScanResult
			{
				IsSuccess = true,
				InputPath = "x",
				Titles = [new TitleInfo { TitleNumber = 1, Chapters = [.. Enumerable.Range(1, 6).Select(n => new ChapterInfo { ChapterNumber = n })] }],
			},
		});

		this._builder = new McpQueueRequestBuilder(this._filesystem, this._scans, this._presets, this._tvdb, Options.Create(new McpOptions()));
	}

	[Fact]
	public async Task Folder_BuildsFilesJobWithSourcePaths()
	{
		var request = new McpQueueEncodeRequest
		{
			Root = "T",
			Path = "Show",
			Selection = "folder",
			PresetLabel = "1080p",
			Tracks = [new McpQueueTrack { SourceRelativePath = "Season1/ep1.mkv", OutputName = "Pilot", SeasonNumber = 1, EpisodeNumber = 1 }],
		};

		var (submission, errors) = await this._builder.BuildAsync(request, "Tester", "oid", CancellationToken.None);

		Assert.Empty(errors);
		Assert.NotNull(submission);
		Assert.Equal("Files", submission!.Mode);
		Assert.Equal("Show", submission.DiscPath);
		Assert.Equal("MCP", submission.CreatedVia);
		Assert.Equal("Season1/ep1.mkv", submission.Tracks[0].SourceRelativePath);
		Assert.Equal(1, submission.Tracks[0].TitleNumber);
	}

	[Fact]
	public async Task File_UsesParentFolderAndFileName()
	{
		var request = new McpQueueEncodeRequest
		{
			Root = "T",
			Path = "Show/Season1/ep1.mkv",
			Selection = "file",
			MovieYear = "2017",
			Tracks = [new McpQueueTrack { OutputName = "Movie", Resolution = "1080p" }],
		};

		var (submission, errors) = await this._builder.BuildAsync(request, null, null, CancellationToken.None);

		Assert.Empty(errors);
		Assert.Equal("Show/Season1", submission!.DiscPath);
		Assert.Equal("ep1.mkv", submission.Tracks[0].SourceRelativePath);
		Assert.Equal("2017", submission.Tracks[0].MovieYear);
	}

	[Fact]
	public async Task Disc_Chapters_ValidRangeIsAccepted()
	{
		var request = new McpQueueEncodeRequest
		{
			Root = "T",
			Path = "Disc",
			Selection = "disc",
			Mode = "chapters",
			Tracks = [new McpQueueTrack { TitleNumber = 1, StartChapter = 3, EndChapter = 4, OutputName = "Episode 2" }],
		};

		var (submission, errors) = await this._builder.BuildAsync(request, null, null, CancellationToken.None);

		Assert.Empty(errors);
		Assert.Equal("Chapters", submission!.Mode);
		Assert.Equal(3, submission.Tracks[0].StartChapter);
		Assert.Equal(4, submission.Tracks[0].EndChapter);
	}

	[Fact]
	public async Task InvalidRequest_ReportsEveryProblem()
	{
		var request = new McpQueueEncodeRequest
		{
			Root = "T",
			Path = "Disc",
			Selection = "disc",
			Mode = "Chapters",
			PresetLabel = "missing",
			Tracks =
			[
				new McpQueueTrack { TitleNumber = 1, StartChapter = 5, EndChapter = 9, OutputName = "a/b" },
				new McpQueueTrack { TitleNumber = 7, StartChapter = 1, EndChapter = 1, OutputName = "x" },
			],
		};

		var (submission, errors) = await this._builder.BuildAsync(request, null, null, CancellationToken.None);

		Assert.Null(submission);
		Assert.Contains(errors, e => e.Contains("out of range"));
		Assert.Contains(errors, e => e.Contains("title 7 does not exist"));
		Assert.Contains(errors, e => e.Contains("presetLabel"));
		Assert.Contains(errors, e => e.Contains("not allowed in file names"));
	}

	[Fact]
	public async Task PerTrackPreset_IsKeptAndValidated()
	{
		this._presets.GetPresetsAsync(Arg.Any<CancellationToken>())
			.Returns([new EncodingPreset { Label = "1080p", PresetName = "a" }, new EncodingPreset { Label = "Decomb", PresetName = "b" }]);
		var request = new McpQueueEncodeRequest
		{
			Root = "T",
			Path = "Disc",
			Selection = "disc",
			Mode = "Titles",
			PresetLabel = "1080p",
			Tracks =
			[
				new McpQueueTrack { TitleNumber = 1, OutputName = "Feature" },
				new McpQueueTrack { TitleNumber = 1, OutputName = "Extra", PresetLabel = "Decomb" },
			],
		};

		var (submission, errors) = await this._builder.BuildAsync(request, null, null, CancellationToken.None);

		Assert.Empty(errors);
		Assert.Null(submission!.Tracks[0].PresetLabel);
		Assert.Equal("Decomb", submission.Tracks[1].PresetLabel);
		Assert.Equal("1080p", submission.PresetLabel);

		request.Tracks[1].PresetLabel = "missing";
		(_, errors) = await this._builder.BuildAsync(request, null, null, CancellationToken.None);
		Assert.Contains(errors, e => e.StartsWith("tracks[1]: presetLabel", StringComparison.Ordinal));
	}

	private static McpQueueEncodeRequest MovieFileRequest(string? imdbId, int? tvdbSeriesId = null) => new()
	{
		Root = "T",
		Path = "Show/Season1/ep1.mkv",
		Selection = "file",
		MovieYear = "2022",
		ImdbId = imdbId,
		TvdbSeriesId = tvdbSeriesId,
		Tracks = [new McpQueueTrack { OutputName = "Spirited", Resolution = "1080p" }],
	};

	[Theory]
	[InlineData("tt10999120", "tt10999120")]
	[InlineData("  tt0133093 ", "tt0133093")]
	[InlineData("", null)]
	[InlineData("   ", null)]
	[InlineData(null, null)]
	public async Task Movie_ImdbId_IsTrimmedAndBlankBecomesNull(string? imdbId, string? expected)
	{
		var (submission, errors) = await this._builder.BuildAsync(MovieFileRequest(imdbId), null, null, CancellationToken.None);

		Assert.Empty(errors);
		Assert.Equal(expected, submission!.ImdbId);
	}

	[Theory]
	[InlineData("10999120")]
	[InlineData("TT10999120")]
	[InlineData("tt")]
	[InlineData("tt12a")]
	[InlineData("nm0000206")]
	[InlineData("tt 123")]
	public async Task Movie_InvalidImdbId_IsRejected(string imdbId)
	{
		var (submission, errors) = await this._builder.BuildAsync(MovieFileRequest(imdbId), null, null, CancellationToken.None);

		Assert.Null(submission);
		Assert.Contains(errors, e => e.StartsWith("imdbId must", StringComparison.Ordinal));
	}

	[Fact]
	public async Task Tv_WithImdbId_IsRejected()
	{
		var (submission, errors) = await this._builder.BuildAsync(MovieFileRequest("tt10999120", tvdbSeriesId: 71326), null, null, CancellationToken.None);

		Assert.Null(submission);
		Assert.Contains(errors, e => e.Contains("imdbId is for movies only", StringComparison.Ordinal));
	}

	[Fact]
	public async Task Tv_WithoutImdbId_IsAccepted()
	{
		this._tvdb.GetSeriesNameAsync(71326, Arg.Any<CancellationToken>()).Returns("Red Dwarf");

		var (submission, errors) = await this._builder.BuildAsync(MovieFileRequest(null, tvdbSeriesId: 71326), null, null, CancellationToken.None);

		Assert.Empty(errors);
		Assert.Null(submission!.ImdbId);
		Assert.Equal("Red Dwarf", submission.TvdbShowName);
	}

	public void Dispose() => Directory.Delete(this._root, recursive: true);
}
