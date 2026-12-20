using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Sannel.Encoding.Manager.Web.Features.Data;
using Sannel.Encoding.Manager.Web.Features.Filesystem.Services;
using Sannel.Encoding.Manager.Web.Features.Queue.Entities;
using Sannel.Encoding.Manager.Web.Features.Queue.Hubs;
using Sannel.Encoding.Manager.Web.Features.Queue.Services;
using Sannel.Encoding.Manager.Web.Features.Settings.Entities;
using Sannel.Encoding.Manager.Web.Features.Verification.Dto;
using Sannel.Encoding.Manager.Web.Features.Verification.Entities;
using Sannel.Encoding.Manager.Web.Features.Verification.Options;
using Sannel.Encoding.Manager.Web.Features.Verification.Services;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Verification;

/// <summary>
/// Runs the verification queue against real folders laid out like the live setup: an output root "Q" with a
/// "tracks" folder, and two library roots "G" and "H".
/// </summary>
public sealed class OutputVerificationServiceTests : IDisposable
{
	private readonly SqliteConnection _connection = new("Data Source=:memory:");
	private readonly IDbContextFactory<AppDbContext> _dbFactory;
	private readonly string _base = Path.Combine(Path.GetTempPath(), $"verification-{Guid.NewGuid():N}");
	private readonly IFilesystemService _filesystem = Substitute.For<IFilesystemService>();
	private readonly IOutputFileVerifier _verifier = Substitute.For<IOutputFileVerifier>();
	private readonly ILibraryCategoryDetector _detector = Substitute.For<ILibraryCategoryDetector>();
	private readonly ISourceLengthService _sourceLength = Substitute.For<ISourceLengthService>();
	private readonly FakeFreeSpace _freeSpace = new();
	private readonly VerificationOptions _options = new();
	private IOutputFileMover _mover = new OutputFileMover(NullLogger<OutputFileMover>.Instance);

	public OutputVerificationServiceTests()
	{
		this._connection.Open();
		this._dbFactory = new TestDbFactory(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(this._connection).Options);
		using var ctx = this._dbFactory.CreateDbContext();
		ctx.Database.EnsureCreated();
		ctx.AppSettings.Add(new AppSettings { TrackDestinationRoot = "Q", TracksFolder = "tracks", LibraryRoots = "G,H" });
		ctx.SaveChanges();

		foreach (var root in (string[])["Q", "G", "H"])
		{
			Directory.CreateDirectory(this.Root(root));
		}

		this._filesystem.ResolvePhysicalPath(Arg.Any<string>(), Arg.Any<string>())
			.Returns(call => call.ArgAt<string>(0) is "Q" or "G" or "H"
				? Path.GetFullPath(Path.Combine(this.Root(call.ArgAt<string>(0)), call.ArgAt<string>(1)))
				: throw new ArgumentException($"Invalid label: '{call.ArgAt<string>(0)}'"));
		this._verifier.VerifyAsync(Arg.Any<string>(), Arg.Any<double>(), Arg.Any<CancellationToken>())
			.Returns(new OutputFileGood(100));
		this._detector.DetectAsync(Arg.Any<EncodeQueueItem>(), Arg.Any<CancellationToken>())
			.Returns(LibraryCategory.Shows);
		this._freeSpace.Set(this.Root("G"), 500);
		this._freeSpace.Set(this.Root("H"), 100);
	}

	private static CancellationToken Ct => TestContext.Current.CancellationToken;

	[Fact]
	public async Task GoodFilesAreMovedIntoTheirLibraryFolderAndTheJobFinishes()
	{
		var job = await this.AddJobAsync("Verifying");
		var service = this.CreateService();
		Assert.True(await this.ReportAsync(service, job, 0, "tracks\\Monk [tvdbid-78490]\\Season 01\\e01.mkv"));
		Assert.True(await this.ReportAsync(service, job, 1, "tracks/Monk [tvdbid-78490]/Season 01/e02.mkv"));

		Assert.True(await service.ProcessNextAsync(Ct));
		await service.FinalizeReadyJobsAsync(Ct);
		Assert.Equal("Verifying", (await this.GetJobAsync(job.Id)).Status); // one file is still waiting

		Assert.True(await service.ProcessNextAsync(Ct));
		Assert.False(await service.ProcessNextAsync(Ct));
		await service.FinalizeReadyJobsAsync(Ct);

		var finished = await this.GetJobAsync(job.Id);
		Assert.Equal("Finished", finished.Status);
		Assert.Equal(LibraryCategory.Shows, finished.LibraryCategory);
		Assert.NotNull(finished.CompletedAt);

		// The first file picks the emptiest drive (G); the second joins the folder the first one made there.
		Assert.All(await service.GetFilesAsync(job.Id, Ct), f =>
		{
			Assert.Equal(EncodeOutputFileStatus.Copied, f.Status);
			Assert.Equal("G", f.DestinationRootLabel);
			Assert.StartsWith("Shows/Monk [tvdbid-78490]/Season 01/", f.DestinationRelativePath);
		});
		Assert.True(File.Exists(this.InRoot("G", "Shows/Monk [tvdbid-78490]/Season 01/e01.mkv")));
		Assert.True(File.Exists(this.InRoot("G", "Shows/Monk [tvdbid-78490]/Season 01/e02.mkv")));
		Assert.False(Directory.Exists(this.InRoot("Q", "tracks/Monk [tvdbid-78490]")));
		await this._detector.Received(1).DetectAsync(Arg.Any<EncodeQueueItem>(), Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData(LibraryCategory.Anime, "Anime")]
	[InlineData(LibraryCategory.AnimeMovies, "Anime Movies")]
	[InlineData(LibraryCategory.Shows, "Shows")]
	[InlineData(LibraryCategory.Movies, "Movies")]
	public async Task EachCategoryOnlyGoesToItsOwnFolder(string category, string folder)
	{
		this._detector.DetectAsync(Arg.Any<EncodeQueueItem>(), Arg.Any<CancellationToken>()).Returns(category);
		var job = await this.AddJobAsync("Verifying");
		var service = this.CreateService();
		await this.ReportAsync(service, job, 0, "tracks/Title (2014)/Title - 1080p.mkv");

		await service.ProcessNextAsync(Ct);

		var moved = Directory.GetFiles(this._base, "Title - 1080p.mkv", SearchOption.AllDirectories);
		Assert.Equal([this.InRoot("G", $"{folder}/Title (2014)/Title - 1080p.mkv")], moved);
	}

	[Fact]
	public async Task ATitleJoinsItsExistingFolderEvenOnTheFullerDrive()
	{
		Directory.CreateDirectory(this.InRoot("H", "Shows/Gilligan's Island [tvdbid-77345]/Season 01"));
		// The same title under another category must not attract the file.
		Directory.CreateDirectory(this.InRoot("G", "Anime/Gilligan's Island [tvdbid-77345]"));
		var job = await this.AddJobAsync("Verifying");
		var service = this.CreateService();
		await this.ReportAsync(service, job, 0, "tracks/Gilligan's Island [tvdbid-77345]/Season 02/e01.mkv");

		await service.ProcessNextAsync(Ct);

		var file = (await service.GetFilesAsync(job.Id, Ct)).Single();
		Assert.Equal("H", file.DestinationRootLabel);
		Assert.True(File.Exists(this.InRoot("H", "Shows/Gilligan's Island [tvdbid-77345]/Season 02/e01.mkv")));
	}

	[Fact]
	public async Task ATitleJoinsTheFolderWithItsProviderIdWhateverItIsCalled()
	{
		// Same id, different name, on the fuller drive; a similar id and the same id in another category must not match.
		Directory.CreateDirectory(this.InRoot("H", "Shows/Monk (2002) [tvdbid-78490]/Season 01"));
		Directory.CreateDirectory(this.InRoot("G", "Shows/Monk Again [tvdbid-784901]"));
		Directory.CreateDirectory(this.InRoot("G", "Anime/Monk [tvdbid-78490]"));
		var job = await this.AddJobAsync("Verifying");
		var service = this.CreateService();
		await this.ReportAsync(service, job, 0, "tracks/Monk [tvdbid-78490]/Season 02/e01.mkv");

		await service.ProcessNextAsync(Ct);

		var file = (await service.GetFilesAsync(job.Id, Ct)).Single();
		Assert.Equal("H", file.DestinationRootLabel);
		Assert.Equal("Shows/Monk (2002) [tvdbid-78490]/Season 02/e01.mkv", file.DestinationRelativePath);
		Assert.True(File.Exists(this.InRoot("H", "Shows/Monk (2002) [tvdbid-78490]/Season 02/e01.mkv")));
		Assert.False(Directory.Exists(this.InRoot("H", "Shows/Monk [tvdbid-78490]")));
	}

	[Fact]
	public async Task AFolderWithTheProviderIdWinsOverOneWithOnlyTheSameName()
	{
		Directory.CreateDirectory(this.InRoot("G", "Movies/Elf (2003)"));
		Directory.CreateDirectory(this.InRoot("H", "Movies/Elf [IMDBID-tt0319343]"));
		this._detector.DetectAsync(Arg.Any<EncodeQueueItem>(), Arg.Any<CancellationToken>()).Returns(LibraryCategory.Movies);
		var job = await this.AddJobAsync("Verifying");
		var service = this.CreateService();
		await this.ReportAsync(service, job, 0, "tracks/Elf (2003) [imdbid-tt0319343]/Elf (2003) - 1080p.mkv");

		await service.ProcessNextAsync(Ct);

		var file = (await service.GetFilesAsync(job.Id, Ct)).Single();
		Assert.Equal("H", file.DestinationRootLabel);
		Assert.Equal("Movies/Elf [IMDBID-tt0319343]/Elf (2003) - 1080p.mkv", file.DestinationRelativePath);
	}

	[Fact]
	public async Task ANewTitleGoesToTheDriveWithTheMostFreeSpace()
	{
		this._freeSpace.Set(this.Root("G"), 50);
		this._freeSpace.Set(this.Root("H"), 900);
		var job = await this.AddJobAsync("Verifying");
		var service = this.CreateService();
		await this.ReportAsync(service, job, 0, "tracks/New Show [tvdbid-1]/Season 01/e01.mkv");

		await service.ProcessNextAsync(Ct);

		Assert.Equal("H", (await service.GetFilesAsync(job.Id, Ct)).Single().DestinationRootLabel);
	}

	[Fact]
	public async Task WhenNoDriveHasRoomTheJobFailsAndTheFileStays()
	{
		this._freeSpace.Set(this.Root("G"), 1);
		this._freeSpace.Set(this.Root("H"), 2);
		var job = await this.AddJobAsync("Verifying");
		var service = this.CreateService();
		await this.ReportAsync(service, job, 0, "tracks/Show/e01.mkv");

		await service.ProcessNextAsync(Ct);
		await service.FinalizeReadyJobsAsync(Ct);

		var failed = await this.GetJobAsync(job.Id);
		Assert.Equal("Failed", failed.Status);
		Assert.Contains("No library root has room", failed.LastError);
		Assert.Equal(EncodeOutputFileStatus.CopyFailed, (await service.GetFilesAsync(job.Id, Ct)).Single().Status);
		Assert.True(File.Exists(this.InRoot("Q", "tracks/Show/e01.mkv")));
	}

	[Fact]
	public async Task AJobWhoseCategoryIsUnknownWaitsUntilOneIsSet()
	{
		this._detector.DetectAsync(Arg.Any<EncodeQueueItem>(), Arg.Any<CancellationToken>()).Returns((string?)null);
		var job = await this.AddJobAsync("Verifying");
		var service = this.CreateService();
		await this.ReportAsync(service, job, 0, "tracks/The Wind Rises (2014)/The Wind Rises - 1080p.mkv");

		Assert.True(await service.ProcessNextAsync(Ct));
		Assert.False(await service.ProcessNextAsync(Ct)); // parked: not retried until a category is set
		await service.FinalizeReadyJobsAsync(Ct);

		var waiting = await this.GetJobAsync(job.Id);
		Assert.Equal("Verifying", waiting.Status);
		Assert.Equal(OutputVerificationService.AwaitingCategoryMessage, waiting.LastError);
		Assert.Null(waiting.LibraryCategory);
		Assert.Equal(EncodeOutputFileStatus.AwaitingCategory, (await service.GetFilesAsync(job.Id, Ct)).Single().Status);
		Assert.True(File.Exists(this.InRoot("Q", "tracks/The Wind Rises (2014)/The Wind Rises - 1080p.mkv")));

		Assert.False(await service.SetCategoryAsync(job.Id, "Cartoons", Ct));
		Assert.True(await service.SetCategoryAsync(job.Id, "Anime Movies", Ct));
		Assert.True(await service.ProcessNextAsync(Ct));
		await service.FinalizeReadyJobsAsync(Ct);

		var finished = await this.GetJobAsync(job.Id);
		Assert.Equal("Finished", finished.Status);
		Assert.Equal(LibraryCategory.AnimeMovies, finished.LibraryCategory);
		Assert.Null(finished.LastError);
		Assert.True(File.Exists(this.InRoot("G", "Anime Movies/The Wind Rises (2014)/The Wind Rises - 1080p.mkv")));
		// Setting the category moves the file; it is not scanned a second time.
		await this._verifier.Received(1).VerifyAsync(Arg.Any<string>(), Arg.Any<double>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task AHeldJobKeepsItsVerifiedFilesInTheOutputRootUntilReleased()
	{
		var job = await this.AddJobAsync("Queued");
		var service = this.CreateService();
		Assert.True(await service.SetHoldAsync(job.Id, true, Ct)); // flagged before it is even encoded
		Assert.False(await service.SetHoldAsync(Guid.NewGuid(), true, Ct));

		await using (var ctx = await this._dbFactory.CreateDbContextAsync(Ct))
		{
			(await ctx.EncodeQueueItems.SingleAsync(i => i.Id == job.Id, Ct)).Status = "Verifying";
			await ctx.SaveChangesAsync(Ct);
		}

		const string path = "tracks/The Simpsons [tvdbid-71663]/Season 29/e04.mkv";
		await this.ReportAsync(service, job, 0, path);
		Assert.True(await service.ProcessNextAsync(Ct));
		Assert.False(await service.ProcessNextAsync(Ct)); // held: not picked up again
		await service.FinalizeReadyJobsAsync(Ct);

		var held = await this.GetJobAsync(job.Id);
		Assert.Equal("Finished", held.Status);
		Assert.True(held.HoldOutputs);
		Assert.Null(held.LastError);
		Assert.Equal(EncodeOutputFileStatus.Held, (await service.GetFilesAsync(job.Id, Ct)).Single().Status);
		Assert.True(File.Exists(this.InRoot("Q", path)));
		Assert.False(Directory.Exists(this.InRoot("G", "Shows")));

		Assert.True(await service.SetHoldAsync(job.Id, false, Ct));
		Assert.Equal("Verifying", (await this.GetJobAsync(job.Id)).Status);
		Assert.True(await service.ProcessNextAsync(Ct));
		await service.FinalizeReadyJobsAsync(Ct);

		var released = await this.GetJobAsync(job.Id);
		Assert.Equal("Finished", released.Status);
		Assert.Equal(EncodeOutputFileStatus.Copied, (await service.GetFilesAsync(job.Id, Ct)).Single().Status);
		Assert.True(File.Exists(this.InRoot("G", "Shows/The Simpsons [tvdbid-71663]/Season 29/e04.mkv")));
		Assert.False(File.Exists(this.InRoot("Q", path)));
		// Releasing moves the file; it is not scanned a second time.
		await this._verifier.Received(1).VerifyAsync(Arg.Any<string>(), Arg.Any<double>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task ABadFileOfAHeldJobIsStillEncodedAgain()
	{
		this._verifier.VerifyAsync(Arg.Any<string>(), Arg.Any<double>(), Arg.Any<CancellationToken>())
			.Returns(new OutputFileBad("Wrong length", 5));
		var job = await this.AddJobAsync("Verifying");
		var service = this.CreateService();
		await service.SetHoldAsync(job.Id, true, Ct);
		await this.ReportAsync(service, job, 0, "tracks/Show/e01.mkv");

		await service.ProcessNextAsync(Ct);
		await service.FinalizeReadyJobsAsync(Ct);

		var requeued = await this.GetJobAsync(job.Id);
		Assert.Equal("Queued", requeued.Status);
		Assert.Equal("[0]", requeued.RetryTrackIndexesJson);
		Assert.True(requeued.HoldOutputs);
	}

	[Fact]
	public async Task ACategorySetByHandIsNotDetectedAgain()
	{
		var job = await this.AddJobAsync("Verifying", libraryCategory: LibraryCategory.Anime);
		var service = this.CreateService();
		await this.ReportAsync(service, job, 0, "tracks/Dragon Ball [tvdbid-76666]/Season 01/e01.mkv");

		await service.ProcessNextAsync(Ct);

		Assert.True(File.Exists(this.InRoot("G", "Anime/Dragon Ball [tvdbid-76666]/Season 01/e01.mkv")));
		await this._detector.DidNotReceive().DetectAsync(Arg.Any<EncodeQueueItem>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task FilesAreVerifiedOldestFirstOneAtATime()
	{
		var job = await this.AddJobAsync("Encoding");
		var now = DateTimeOffset.UtcNow;
		this.WriteTrack("tracks/newer.mkv");
		this.WriteTrack("tracks/older.mkv");
		await using (var ctx = await this._dbFactory.CreateDbContextAsync(Ct))
		{
			ctx.EncodeOutputFiles.Add(new EncodeOutputFile { QueueItemId = job.Id, TrackIndex = 0, RelativePath = "tracks/newer.mkv", CreatedAt = now });
			ctx.EncodeOutputFiles.Add(new EncodeOutputFile { QueueItemId = job.Id, TrackIndex = 1, RelativePath = "tracks/older.mkv", CreatedAt = now.AddMinutes(-5) });
			await ctx.SaveChangesAsync(Ct);
		}

		await this.CreateService().ProcessNextAsync(Ct);

		await this._verifier.Received(1).VerifyAsync(Arg.Any<string>(), Arg.Any<double>(), Arg.Any<CancellationToken>());
		await this._verifier.Received(1).VerifyAsync(this.InRoot("Q", "tracks/older.mkv"), Arg.Any<double>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task ABadFileRequeuesOnlyItsTrack()
	{
		var job = await this.AddJobAsync("Verifying");
		var service = this.CreateService();
		await this.ReportAsync(service, job, 0, "tracks/Show/good.mkv");
		await this.ReportAsync(service, job, 2, "tracks/Show/bad.mkv");
		this._verifier.VerifyAsync(this.InRoot("Q", "tracks/Show/bad.mkv"), Arg.Any<double>(), Arg.Any<CancellationToken>())
			.Returns(new OutputFileBad("Wrong length: 0:00:40 instead of 0:01:40.", 40));

		await service.ProcessNextAsync(Ct);
		await service.ProcessNextAsync(Ct);
		await service.FinalizeReadyJobsAsync(Ct);

		var requeued = await this.GetJobAsync(job.Id);
		Assert.Equal("Queued", requeued.Status);
		Assert.Equal("[2]", requeued.RetryTrackIndexesJson);
		Assert.Equal(1, requeued.VerifyAttempt);
		Assert.Equal("runner-1", requeued.RunnerName); // still shows who encoded it until a runner claims it again
		Assert.NotNull(requeued.CompletedAt);
		Assert.Contains("bad.mkv: Wrong length", requeued.LastError);
		Assert.True(File.Exists(this.InRoot("Q", "tracks/Show/bad.mkv"))); // a bad file never reaches the library
		Assert.True(File.Exists(this.InRoot("G", "Shows/Show/good.mkv")));

		// The runner encodes the track again and reports it: the file goes back in the queue.
		await service.RegisterOutputAsync(job.Id, new ReportedOutput(2, 1, "tracks/Show/bad.mkv", 100), Ct);
		var again = (await service.GetFilesAsync(job.Id, Ct)).Single(f => f.TrackIndex == 2);
		Assert.Equal(EncodeOutputFileStatus.Pending, again.Status);
		Assert.Equal(2, again.Attempt);
		Assert.Null(again.Error);
	}

	[Fact]
	public async Task TheServersOwnMeasurementOfTheSourceIsTheExpectedLength()
	{
		var job = await this.AddJobAsync("Verifying");
		var service = this.CreateService();
		await this.ReportAsync(service, job, 3, "tracks/Show/e01.mkv"); // the runner says 100 s
		this._sourceLength.GetExpectedSecondsAsync(Arg.Is<EncodeQueueItem>(j => j.Id == job.Id), 3, Arg.Any<CancellationToken>())
			.Returns(5489d);

		await service.ProcessNextAsync(Ct);

		await this._verifier.Received(1).VerifyAsync(Arg.Any<string>(), 5489, Arg.Any<CancellationToken>());
		Assert.Equal(5489, (await service.GetFilesAsync(job.Id, Ct)).Single().ExpectedDurationSeconds);
	}

	[Fact]
	public async Task AMediaFileTheServerCannotMeasureUsesTheRunnersLength()
	{
		var job = await this.AddJobAsync("Verifying", mode: "Files");
		var service = this.CreateService();
		await this.ReportAsync(service, job, 0, "tracks/Show/e01.mkv");
		this._sourceLength.GetExpectedSecondsAsync(Arg.Any<EncodeQueueItem>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
			.Returns((double?)null);

		await service.ProcessNextAsync(Ct);

		await this._verifier.Received(1).VerifyAsync(Arg.Any<string>(), 100, Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData("Titles")]
	[InlineData("Chapters")]
	public async Task ADiscTheServerCannotMeasureIsVerifiedWithoutASourceLength(string mode)
	{
		var job = await this.AddJobAsync("Verifying", mode: mode);
		var service = this.CreateService();
		await this.ReportAsync(service, job, 0, "tracks/Show/e01.mkv"); // the runner says 100 s: not used for a disc
		this._sourceLength.GetExpectedSecondsAsync(Arg.Any<EncodeQueueItem>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
			.Returns((double?)null);

		await service.ProcessNextAsync(Ct);
		await service.FinalizeReadyJobsAsync(Ct);

		await this._verifier.Received(1).VerifyAsync(Arg.Any<string>(), 0, Arg.Any<CancellationToken>());
		Assert.Equal(0, (await service.GetFilesAsync(job.Id, Ct)).Single().ExpectedDurationSeconds);
		Assert.Equal("Finished", (await this.GetJobAsync(job.Id)).Status);
	}

	[Fact]
	public async Task ARejectedFileCanBeVerifiedAgainWithoutEncoding()
	{
		var job = await this.AddJobAsync("Verifying");
		var service = this.CreateService();
		await this.ReportAsync(service, job, 0, "tracks/Show/e01.mkv");
		this._verifier.VerifyAsync(Arg.Any<string>(), Arg.Any<double>(), Arg.Any<CancellationToken>())
			.Returns(new OutputFileBad("Wrong length: only 0:00:00 of 0:01:40 could be decoded.", 0));
		await service.ProcessNextAsync(Ct);
		await service.FinalizeReadyJobsAsync(Ct);
		Assert.Equal("Queued", (await this.GetJobAsync(job.Id)).Status);

		// The rejection was wrong (a verifier bug, since fixed): check the file where it is.
		this._verifier.VerifyAsync(Arg.Any<string>(), Arg.Any<double>(), Arg.Any<CancellationToken>())
			.Returns(new OutputFileGood(100));
		Assert.True(await service.VerifyAgainAsync(job.Id, Ct));

		var checking = await this.GetJobAsync(job.Id);
		Assert.Equal("Verifying", checking.Status);
		Assert.Null(checking.RetryTrackIndexesJson);
		Assert.Null(checking.LastError);
		Assert.Equal(0, checking.VerifyAttempt);

		await service.ProcessNextAsync(Ct);
		await service.FinalizeReadyJobsAsync(Ct);

		Assert.Equal("Finished", (await this.GetJobAsync(job.Id)).Status);
		Assert.True(File.Exists(this.InRoot("G", "Shows/Show/e01.mkv")));
		Assert.False(await service.VerifyAgainAsync(job.Id, Ct)); // nothing left to check
	}

	[Fact]
	public async Task AJobARunnerIsReEncodingCannotBeVerifiedAgain()
	{
		var job = await this.AddJobAsync("Encoding", retryTrackIndexesJson: "[0]");
		await using (var ctx = await this._dbFactory.CreateDbContextAsync(Ct))
		{
			ctx.EncodeOutputFiles.Add(new EncodeOutputFile { QueueItemId = job.Id, TrackIndex = 0, RelativePath = "tracks/a.mkv", Status = EncodeOutputFileStatus.Bad });
			await ctx.SaveChangesAsync(Ct);
		}

		Assert.False(await this.CreateService().VerifyAgainAsync(job.Id, Ct));
		Assert.Equal("Encoding", (await this.GetJobAsync(job.Id)).Status);
	}

	[Fact]
	public async Task AJobOutOfRetriesFailsWithTheReasons()
	{
		var job = await this.AddJobAsync("Verifying", verifyAttempt: this._options.MaxRetries);
		var service = this.CreateService();
		await this.ReportAsync(service, job, 0, "tracks/bad.mkv");
		this._verifier.VerifyAsync(Arg.Any<string>(), Arg.Any<double>(), Arg.Any<CancellationToken>())
			.Returns(new OutputFileBad("ffmpeg found errors: Read error", 100));

		await service.ProcessNextAsync(Ct);
		await service.FinalizeReadyJobsAsync(Ct);

		var failed = await this.GetJobAsync(job.Id);
		Assert.Equal("Failed", failed.Status);
		Assert.Equal("1 file(s) failed verification: bad.mkv: ffmpeg found errors: Read error", failed.LastError);
		Assert.Equal("runner-1", failed.RunnerName);

		// A manual "re-encode bad files" gives it a fresh retry budget.
		Assert.True(await service.RequeueBadTracksAsync(job.Id, Ct));
		var requeued = await this.GetJobAsync(job.Id);
		Assert.Equal("Queued", requeued.Status);
		Assert.Equal("[0]", requeued.RetryTrackIndexesJson);
		Assert.Equal(0, requeued.VerifyAttempt);
	}

	[Fact]
	public async Task AFileThatCannotBeMovedFailsTheJobWithoutReEncoding()
	{
		this._mover = Substitute.For<IOutputFileMover>();
		this._mover.MoveAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.ThrowsAsync(new IOException("Permission denied"));
		var job = await this.AddJobAsync("Verifying");
		var service = this.CreateService();
		await this.ReportAsync(service, job, 0, "tracks/a.mkv");

		await service.ProcessNextAsync(Ct);
		await service.FinalizeReadyJobsAsync(Ct);

		var failed = await this.GetJobAsync(job.Id);
		Assert.Equal("Failed", failed.Status);
		Assert.Contains("Could not move the file to G/Shows/a.mkv: Permission denied", failed.LastError);
		Assert.Equal(EncodeOutputFileStatus.CopyFailed, (await service.GetFilesAsync(job.Id, Ct)).Single().Status);
	}

	[Fact]
	public async Task WithoutFfmpegTheFileWaits()
	{
		var job = await this.AddJobAsync("Verifying");
		var service = this.CreateService();
		await this.ReportAsync(service, job, 0, "tracks/a.mkv");
		this._verifier.VerifyAsync(Arg.Any<string>(), Arg.Any<double>(), Arg.Any<CancellationToken>())
			.Returns(new OutputCheckUnavailable("ffmpeg was not found."));

		Assert.False(await service.ProcessNextAsync(Ct));
		await service.FinalizeReadyJobsAsync(Ct);

		Assert.Equal(EncodeOutputFileStatus.Pending, (await service.GetFilesAsync(job.Id, Ct)).Single().Status);
		Assert.Equal("Verifying", (await this.GetJobAsync(job.Id)).Status);
	}

	[Fact]
	public async Task NothingIsRegisteredWhenNoLibraryRootIsChosen()
	{
		await this.SetLibraryRootsAsync(null);
		var job = await this.AddJobAsync("Encoding");
		var service = this.CreateService();

		Assert.False(await this.ReportAsync(service, job, 0, "tracks/a.mkv"));
		Assert.Empty(await service.GetFilesAsync(job.Id, Ct));
	}

	[Fact]
	public async Task TurningVerificationOffReleasesWaitingFilesAndFinishesTheJob()
	{
		var job = await this.AddJobAsync("Verifying");
		var service = this.CreateService();
		await this.ReportAsync(service, job, 0, "tracks/a.mkv");
		await this.SetLibraryRootsAsync(null);

		await service.ProcessNextAsync(Ct);
		await service.FinalizeReadyJobsAsync(Ct);

		Assert.Empty(await service.GetFilesAsync(job.Id, Ct));
		Assert.Equal("Finished", (await this.GetJobAsync(job.Id)).Status);
		Assert.True(File.Exists(this.InRoot("Q", "tracks/a.mkv")));
		await this._verifier.DidNotReceive().VerifyAsync(Arg.Any<string>(), Arg.Any<double>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task APathOutsideTheRootIsRejected()
	{
		var job = await this.AddJobAsync("Encoding");
		this._filesystem.ResolvePhysicalPath(Arg.Any<string>(), "../etc/passwd")
			.Throws(new ArgumentException("Invalid path: the specified path is not allowed."));

		Assert.False(await this.CreateService().RegisterOutputAsync(job.Id, new ReportedOutput(0, 1, "../etc/passwd", 1), Ct));
	}

	[Fact]
	public async Task InterruptedFilesGoBackInTheQueueWithoutLosingAPassedCheck()
	{
		var job = await this.AddJobAsync("Verifying");
		await using (var ctx = await this._dbFactory.CreateDbContextAsync(Ct))
		{
			ctx.EncodeOutputFiles.Add(new EncodeOutputFile { QueueItemId = job.Id, TrackIndex = 0, RelativePath = "a.mkv", Status = EncodeOutputFileStatus.Verifying });
			ctx.EncodeOutputFiles.Add(new EncodeOutputFile { QueueItemId = job.Id, TrackIndex = 1, RelativePath = "b.mkv", Status = EncodeOutputFileStatus.Copying });
			ctx.EncodeOutputFiles.Add(new EncodeOutputFile { QueueItemId = job.Id, TrackIndex = 2, RelativePath = "c.mkv", Status = EncodeOutputFileStatus.Copied });
			await ctx.SaveChangesAsync(Ct);
		}

		var service = this.CreateService();
		await service.ResetInterruptedAsync(Ct);

		Assert.Equal(
			[EncodeOutputFileStatus.Pending, EncodeOutputFileStatus.Verified, EncodeOutputFileStatus.Copied],
			(await service.GetFilesAsync(job.Id, Ct)).Select(f => f.Status));
	}

	[Fact]
	public async Task ResettingAJobToQueuedForgetsItsVerificationResults()
	{
		var job = await this.AddJobAsync("Failed", verifyAttempt: 2, retryTrackIndexesJson: "[1]");
		var service = this.CreateService();
		await using (var ctx = await this._dbFactory.CreateDbContextAsync(Ct))
		{
			ctx.EncodeOutputFiles.Add(new EncodeOutputFile { QueueItemId = job.Id, TrackIndex = 1, RelativePath = "b.mkv", Status = EncodeOutputFileStatus.Bad });
			await ctx.SaveChangesAsync(Ct);
		}

		var queue = new EncodeQueueService(this._dbFactory, Substitute.For<IHubContext<QueueHub>>(), new QueueChangeNotifier());
		Assert.True(await queue.ResetToQueuedAsync(job.Id, Ct));

		var reset = await this.GetJobAsync(job.Id);
		Assert.Equal("Queued", reset.Status);
		Assert.Null(reset.RetryTrackIndexesJson);
		Assert.Equal(0, reset.VerifyAttempt);
		Assert.Equal("runner-1", reset.RunnerName);
		Assert.Empty(await service.GetFilesAsync(job.Id, Ct));
	}

	[Fact]
	public async Task ImportedFilesAreVerifiedWithoutASourceLengthAndMovedWithoutEncoding()
	{
		this.WriteTrack("tracks/Dig (2026) [tvdbid-463422]/Season 01/s01e02 - Pretty Woman.mkv");
		this.WriteTrack("tracks/Dig (2026) [tvdbid-463422]/Season 01/s01e01 - Pilot.mkv");
		this.WriteTrack("tracks/Dig (2026) [tvdbid-463422]/Season 01/s01e01 - Pilot-thumb.jpg");
		var service = this.CreateService();

		var result = await service.ImportAsync(
			new OutputImportRequest { RelativePath = "tracks/Dig (2026) [tvdbid-463422]", Name = "Dig S01", TvdbId = 463422, CreatedVia = "MCP" },
			Ct);

		Assert.Null(result.Error);
		Assert.Equal(
			["tracks/Dig (2026) [tvdbid-463422]/Season 01/s01e01 - Pilot.mkv", "tracks/Dig (2026) [tvdbid-463422]/Season 01/s01e02 - Pretty Woman.mkv"],
			result.Files);
		var job = await this.GetJobAsync(result.JobId!.Value);
		Assert.Equal(OutputVerificationService.ImportMode, job.Mode);
		Assert.Equal("Verifying", job.Status);
		Assert.Equal(463422, job.TvdbId);
		Assert.Equal("Dig S01", job.Name);

		Assert.True(await service.ProcessNextAsync(Ct));
		Assert.True(await service.ProcessNextAsync(Ct));
		await service.FinalizeReadyJobsAsync(Ct);

		Assert.Equal("Finished", (await this.GetJobAsync(job.Id)).Status);
		Assert.True(File.Exists(this.InRoot("G", "Shows/Dig (2026) [tvdbid-463422]/Season 01/s01e01 - Pilot.mkv")));
		Assert.True(File.Exists(this.InRoot("G", "Shows/Dig (2026) [tvdbid-463422]/Season 01/s01e02 - Pretty Woman.mkv")));
		await this._verifier.Received(2).VerifyAsync(Arg.Any<string>(), 0, Arg.Any<CancellationToken>());
		await this._sourceLength.DidNotReceive().GetExpectedSecondsAsync(Arg.Any<EncodeQueueItem>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task ABadImportedFileFailsTheJobAndIsNeverEncoded()
	{
		this.WriteTrack("tracks/Movie (2020)/Movie - 1080p.mkv");
		this._verifier.VerifyAsync(Arg.Any<string>(), Arg.Any<double>(), Arg.Any<CancellationToken>())
			.Returns(new OutputFileBad("Decode errors.", 50));
		var service = this.CreateService();
		var result = await service.ImportAsync(
			new OutputImportRequest { RelativePath = "tracks/Movie (2020)/Movie - 1080p.mkv", LibraryCategory = LibraryCategory.Movies },
			Ct);

		await service.ProcessNextAsync(Ct);
		await service.FinalizeReadyJobsAsync(Ct);

		var job = await this.GetJobAsync(result.JobId!.Value);
		Assert.Equal("Failed", job.Status);
		Assert.Equal(0, job.VerifyAttempt);
		Assert.False(await service.RequeueBadTracksAsync(job.Id, Ct));
		var queue = new EncodeQueueService(this._dbFactory, Substitute.For<IHubContext<QueueHub>>(), new QueueChangeNotifier());
		Assert.False(await queue.ResetToQueuedAsync(job.Id, Ct));
		Assert.True(File.Exists(this.InRoot("Q", "tracks/Movie (2020)/Movie - 1080p.mkv")));
	}

	[Fact]
	public async Task ImportRefusesPathsOutsideTheOutputRootAndFilesAlreadyQueued()
	{
		this.WriteTrack("tracks/Show/e01.mkv");
		var service = this.CreateService();

		Assert.NotNull((await service.ImportAsync(new OutputImportRequest { RelativePath = "" }, Ct)).Error);
		Assert.NotNull((await service.ImportAsync(new OutputImportRequest { RelativePath = "tracks/Missing" }, Ct)).Error);
		Assert.NotNull((await service.ImportAsync(new OutputImportRequest { RelativePath = "tracks/Show", LibraryCategory = "Music" }, Ct)).Error);
		Assert.Null((await service.ImportAsync(new OutputImportRequest { RelativePath = "tracks/Show" }, Ct)).Error);

		var again = await service.ImportAsync(new OutputImportRequest { RelativePath = "tracks/Show" }, Ct);
		Assert.Null(again.JobId);
		Assert.Contains("tracks/Show/e01.mkv", again.Error);

		await this.SetLibraryRootsAsync(null);
		Assert.Contains("off", (await service.ImportAsync(new OutputImportRequest { RelativePath = "tracks/Show" }, Ct)).Error);
	}

	private OutputVerificationService CreateService() => new(
		this._dbFactory,
		this._filesystem,
		this._verifier,
		this._mover,
		this._sourceLength,
		this._detector,
		new LibraryDestinationResolver(this._filesystem, this._freeSpace),
		new QueueChangeNotifier(),
		Substitute.For<IHubContext<QueueHub>>(),
		Microsoft.Extensions.Options.Options.Create(this._options),
		NullLogger<OutputVerificationService>.Instance);

	private string Root(string label) => Path.Combine(this._base, label);

	private string InRoot(string label, string relativePath) =>
		Path.GetFullPath(Path.Combine(this.Root(label), relativePath));

	/// <summary>Writes a 10-byte "encode" into the output root.</summary>
	private void WriteTrack(string relativePath)
	{
		var path = this.InRoot("Q", relativePath.Replace('\\', '/'));
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, "0123456789");
	}

	/// <summary>What a runner does: writes the file, then reports it.</summary>
	private Task<bool> ReportAsync(OutputVerificationService service, EncodeQueueItem job, int trackIndex, string relativePath)
	{
		this.WriteTrack(relativePath);
		return service.RegisterOutputAsync(job.Id, new ReportedOutput(trackIndex, 1, relativePath, 100), Ct);
	}

	private async Task SetLibraryRootsAsync(string? roots)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(Ct);
		(await ctx.AppSettings.SingleAsync(Ct)).LibraryRoots = roots;
		await ctx.SaveChangesAsync(Ct);
	}

	private async Task<EncodeQueueItem> AddJobAsync(
		string status, int verifyAttempt = 0, string? retryTrackIndexesJson = null, string? libraryCategory = null, string mode = "Titles")
	{
		var job = new EncodeQueueItem
		{
			DiscPath = "discs/a",
			Mode = mode,
			Status = status,
			RunnerName = "runner-1",
			VerifyAttempt = verifyAttempt,
			RetryTrackIndexesJson = retryTrackIndexesJson,
			LibraryCategory = libraryCategory,
		};
		await using var ctx = await this._dbFactory.CreateDbContextAsync(Ct);
		ctx.EncodeQueueItems.Add(job);
		await ctx.SaveChangesAsync(Ct);
		return job;
	}

	private async Task<EncodeQueueItem> GetJobAsync(Guid id)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(Ct);
		return await ctx.EncodeQueueItems.AsNoTracking().SingleAsync(i => i.Id == id, Ct);
	}

	public void Dispose()
	{
		this._connection.Dispose();
		Directory.Delete(this._base, recursive: true);
	}

	private sealed class TestDbFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
	{
		public AppDbContext CreateDbContext() => new(options);
	}

	private sealed class FakeFreeSpace : IFreeSpaceProvider
	{
		private readonly Dictionary<string, long> _bytes = [];

		public void Set(string path, long bytes) => this._bytes[Path.GetFullPath(path)] = bytes;

		public long? GetAvailableBytes(string path) =>
			this._bytes.TryGetValue(Path.GetFullPath(path), out var bytes) ? bytes : null;
	}
}
