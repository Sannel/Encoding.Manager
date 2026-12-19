using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Sannel.Encoding.Manager.HandBrake;
using Sannel.Encoding.Manager.Web.Features.Data;
using Sannel.Encoding.Manager.Web.Features.Filesystem.Services;
using Sannel.Encoding.Manager.Web.Features.Interlace.Dto;
using Sannel.Encoding.Manager.Web.Features.Interlace.Services;
using Sannel.Encoding.Manager.Web.Features.Queue.Entities;
using Sannel.Encoding.Manager.Web.Features.Scan.Entities;
using Sannel.Encoding.Manager.Web.Features.Verification.Services;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Verification;

/// <summary>The server works out a track's expected length from the source itself.</summary>
public sealed class SourceLengthServiceTests : IDisposable
{
	private const string ScanJson = """
		JSON Title Set: { "TitleList": [
			{ "Index": 1, "Duration": { "Hours": 0, "Minutes": 10, "Seconds": 0 },
			  "ChapterList": [
				{ "Name": "Chapter 1", "Duration": { "Hours": 0, "Minutes": 4, "Seconds": 0 } },
				{ "Name": "Chapter 2", "Duration": { "Hours": 0, "Minutes": 6, "Seconds": 0 } } ] },
			{ "Index": 2, "Duration": { "Hours": 1, "Minutes": 30, "Seconds": 0 }, "ChapterList": [] } ] }
		""";

	private readonly SqliteConnection _connection = new("Data Source=:memory:");
	private readonly IDbContextFactory<AppDbContext> _dbFactory;
	private readonly string _root = Path.Combine(Path.GetTempPath(), $"source-length-{Guid.NewGuid():N}");
	private readonly IFilesystemService _filesystem = Substitute.For<IFilesystemService>();
	private readonly IProcessRunner _runner = Substitute.For<IProcessRunner>();
	private readonly IFfmpegLocator _locator = Substitute.For<IFfmpegLocator>();

	public SourceLengthServiceTests()
	{
		this._connection.Open();
		this._dbFactory = new TestDbFactory(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(this._connection).Options);
		using var ctx = this._dbFactory.CreateDbContext();
		ctx.Database.EnsureCreated();

		Directory.CreateDirectory(this._root);
		this._filesystem.ResolvePhysicalPath(Arg.Any<string>(), Arg.Any<string>())
			.Returns(call => call.ArgAt<string>(0) == "Q"
				? Path.GetFullPath(Path.Combine(this._root, call.ArgAt<string>(1)))
				: throw new ArgumentException($"Invalid label: '{call.ArgAt<string>(0)}'"));
		this._locator.GetAsync(Arg.Any<CancellationToken>())
			.Returns(new FfmpegInfo(true, true, "ffmpeg", "ffmpeg version 8", null));
	}

	private static CancellationToken Ct => TestContext.Current.CancellationToken;

	[Fact]
	public async Task AMediaFileIsMeasuredByTheServerWithFfmpeg()
	{
		var file = this.WriteSource("Encoded/Movies/film.mkv");
		this._runner.RunAsync("ffmpeg", Arg.Is<IReadOnlyList<string>>(a => a.Contains(file)), Arg.Any<CancellationToken>())
			.Returns(new ProcessResult { ExitCode = 1, StandardOutput = string.Empty, StandardError ="  Duration: 01:31:29.04, start: 0.000000, bitrate: 5561 kb/s" });
		var job = Job("Encoded/Movies", """[ { "TitleNumber": 1, "SourceRelativePath": "film.mkv", "OutputName": "Film" } ]""");

		var seconds = await this.CreateService().GetExpectedSecondsAsync(job, 0, Ct);

		Assert.Equal(5489.04, seconds!.Value, 2);
	}

	[Fact]
	public async Task ADiscTitleComesFromTheServersOwnScan()
	{
		var disc = Path.GetFullPath(Path.Combine(this._root, "Discs/SHOW_D1"));
		Directory.CreateDirectory(disc);
		await this.SaveScanAsync(disc);
		var job = Job("Discs/SHOW_D1", """
			[ { "TitleNumber": 2, "OutputName": "Feature" },
			  { "TitleNumber": 1, "StartChapter": 2, "EndChapter": 2, "OutputName": "Episode 2" },
			  { "TitleNumber": 9, "OutputName": "Not on the disc" } ]
			""");
		var service = this.CreateService();

		Assert.Equal(5400, await service.GetExpectedSecondsAsync(job, 0, Ct));
		Assert.Equal(360, await service.GetExpectedSecondsAsync(job, 1, Ct)); // the chapter range, not the title
		Assert.Null(await service.GetExpectedSecondsAsync(job, 2, Ct));
		Assert.Null(await service.GetExpectedSecondsAsync(job, 7, Ct)); // no such track
		await this._runner.DidNotReceive().RunAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task NothingIsGuessedWhenTheServerCannotSeeTheSource()
	{
		var service = this.CreateService();
		var track = """[ { "TitleNumber": 1, "OutputName": "Feature" } ]""";

		// A disc the server never scanned, a root the server does not have, and a job with no root at all.
		Directory.CreateDirectory(Path.Combine(this._root, "Discs/UNSCANNED"));
		Assert.Null(await service.GetExpectedSecondsAsync(Job("Discs/UNSCANNED", track), 0, Ct));
		Assert.Null(await service.GetExpectedSecondsAsync(Job("Discs/SHOW_D1", track, rootLabel: "Z"), 0, Ct));
		Assert.Null(await service.GetExpectedSecondsAsync(Job("Discs/SHOW_D1", track, rootLabel: null), 0, Ct));
	}

	[Fact]
	public async Task WithoutFfmpegAFileHasNoMeasuredLength()
	{
		this.WriteSource("Encoded/film.mkv");
		this._locator.GetAsync(Arg.Any<CancellationToken>())
			.Returns(new FfmpegInfo(false, false, "ffmpeg", string.Empty, "ffmpeg was not found."));
		var job = Job("Encoded", """[ { "TitleNumber": 1, "SourceRelativePath": "film.mkv", "OutputName": "Film" } ]""");

		Assert.Null(await this.CreateService().GetExpectedSecondsAsync(job, 0, Ct));
	}

	private SourceLengthService CreateService() => new(
		this._dbFactory, this._filesystem, this._runner, this._locator, NullLogger<SourceLengthService>.Instance);

	private static EncodeQueueItem Job(string discPath, string tracksJson, string? rootLabel = "Q") =>
		new() { DiscRootLabel = rootLabel, DiscPath = discPath, TracksJson = tracksJson };

	private string WriteSource(string relativePath)
	{
		var path = Path.GetFullPath(Path.Combine(this._root, relativePath));
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, "source");
		return path;
	}

	private async Task SaveScanAsync(string inputPath)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(Ct);
		// Older than the scan cache's 24 hours: the length of a ripped disc does not go stale.
		ctx.DiscScanCache.Add(new DiscScanCache { InputPath = inputPath, ScanJson = ScanJson, CachedAt = DateTimeOffset.UtcNow.AddDays(-30) });
		await ctx.SaveChangesAsync(Ct);
	}

	public void Dispose()
	{
		this._connection.Dispose();
		Directory.Delete(this._root, recursive: true);
	}

	private sealed class TestDbFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
	{
		public AppDbContext CreateDbContext() => new(options);
	}
}
