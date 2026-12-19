using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Sannel.Encoding.Manager.HandBrake;
using Sannel.Encoding.Manager.Web.Features.Interlace.Dto;
using Sannel.Encoding.Manager.Web.Features.Interlace.Services;
using Sannel.Encoding.Manager.Web.Features.Verification.Dto;
using Sannel.Encoding.Manager.Web.Features.Verification.Options;
using Sannel.Encoding.Manager.Web.Features.Verification.Services;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Verification;

public sealed class OutputFileVerifierTests : IDisposable
{
	private const string Header = """
		Input #0, matroska,webm, from 'movie.mkv':
		  Duration: 01:30:00.50, start: 0.000000, bitrate: 4000 kb/s
		At least one output file must be specified
		""";

	private readonly string _file = Path.Combine(Path.GetTempPath(), $"verify-{Guid.NewGuid():N}.mkv");

	public OutputFileVerifierTests() => File.WriteAllText(this._file, "not really a video");

	[Fact]
	public async Task GoodFilePassesBothChecks()
	{
		var runner = CreateRunner(Header, scanErrors: string.Empty);

		var result = await CreateVerifier(runner).VerifyAsync(this._file, 5400, TestContext.Current.CancellationToken);

		var good = Assert.IsType<OutputFileGood>(result.Value);
		Assert.Equal(5400.5, good.DurationSeconds, 3);
	}

	[Theory]
	[InlineData(5200)] // file is too long
	[InlineData(5600)] // file is too short
	public async Task WrongLengthIsBadAndSkipsTheErrorScan(double expected)
	{
		var runner = CreateRunner(Header, scanErrors: string.Empty);

		var result = await CreateVerifier(runner).VerifyAsync(this._file, expected, TestContext.Current.CancellationToken);

		var bad = Assert.IsType<OutputFileBad>(result.Value);
		Assert.StartsWith("Wrong length: 1:30:00 instead of", bad.Reason);
		Assert.Equal(5400.5, bad.DurationSeconds);
		await runner.DidNotReceive().RunAsync(Arg.Any<string>(), Arg.Is<IEnumerable<string>>(a => a.Contains("null")), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task LengthWithinTheToleranceIsAccepted()
	{
		var runner = CreateRunner(Header, scanErrors: string.Empty);

		// 1% of 5450 s = 54.5 s, more than the 49.5 s difference.
		var result = await CreateVerifier(runner).VerifyAsync(this._file, 5450, TestContext.Current.CancellationToken);

		Assert.IsType<OutputFileGood>(result.Value);
	}

	[Fact]
	public async Task UnknownExpectedLengthSkipsTheLengthCheck()
	{
		var result = await CreateVerifier(CreateRunner(Header, string.Empty)).VerifyAsync(this._file, 0, TestContext.Current.CancellationToken);

		Assert.IsType<OutputFileGood>(result.Value);
	}

	[Fact]
	public async Task WithoutAnExpectedLengthACutOffFileIsStillCaughtAgainstItsOwnHeader()
	{
		// The header says 1:30:00, only 0:54:00 decodes.
		var runner = CreateRunner(Header, scanErrors: string.Empty, scanProgress: "out_time_us=3240000000\nprogress=end\n");

		var result = await CreateVerifier(runner).VerifyAsync(this._file, 0, TestContext.Current.CancellationToken);

		var bad = Assert.IsType<OutputFileBad>(result.Value);
		Assert.Equal("Wrong length: only 0:54:00 of 1:30:00 could be decoded.", bad.Reason);
	}

	[Fact]
	public async Task DecodeErrorsAreBad()
	{
		var runner = CreateRunner(Header, scanErrors: "[matroska @ 0x1] Read error\n[av1 @ 0x2] Error parsing OBU data\n");

		var result = await CreateVerifier(runner).VerifyAsync(this._file, 5400, TestContext.Current.CancellationToken);

		var bad = Assert.IsType<OutputFileBad>(result.Value);
		Assert.Contains("Read error | [av1 @ 0x2] Error parsing OBU data", bad.Reason);
	}

	[Fact]
	public async Task TheHarmlessOpusLineIsNotAnError()
	{
		// ffmpeg prints this for every good Opus track in a Matroska file, HandBrake's included.
		var runner = CreateRunner(Header, scanErrors: "[opus @ 0x1] Error parsing Opus packet header.\n    Last message repeated 2 times\n");

		var result = await CreateVerifier(runner).VerifyAsync(this._file, 5400, TestContext.Current.CancellationToken);

		Assert.IsType<OutputFileGood>(result.Value);
	}

	[Fact]
	public async Task TheErrorScanKeepsTheFilesOwnTimestamps()
	{
		// Re-timing frames to the frame rate made ffmpeg report "non monotonically increasing dts" in good
		// 59.94 fps HandBrake files, so the scan must leave the timestamps as stored.
		var runner = CreateRunner(Header, scanErrors: string.Empty);

		await CreateVerifier(runner).VerifyAsync(this._file, 5400, TestContext.Current.CancellationToken);

		await runner.Received(1).RunAsync(
			Arg.Any<string>(),
			Arg.Is<IEnumerable<string>>(a => ContainsInOrder(a, "-fps_mode", "passthrough") && ContainsInOrder(a, "-enc_time_base:v", "demux")),
			Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task AFileThatDecodesShortIsBadEvenWhenItsHeaderLooksRight()
	{
		// A truncated Matroska file keeps the full duration in its header; only the decode shows the real length.
		var runner = CreateRunner(Header, scanErrors: string.Empty, scanProgress: "out_time_us=1000000\nprogress=continue\nout_time_us=3240000000\nprogress=end\n");

		var result = await CreateVerifier(runner).VerifyAsync(this._file, 5400, TestContext.Current.CancellationToken);

		var bad = Assert.IsType<OutputFileBad>(result.Value);
		Assert.Equal("Wrong length: only 0:54:00 of 1:30:00 could be decoded.", bad.Reason);
	}

	[Fact]
	public async Task RealFfmpegAcceptsAGoodFileAndRejectsATruncatedOne()
	{
		var ct = TestContext.Current.CancellationToken;
		var processRunner = new ProcessRunner();
		var locator = new FfmpegLocator(
			processRunner,
			Microsoft.Extensions.Options.Options.Create(new Sannel.Encoding.Manager.Web.Features.Interlace.Options.InterlaceOptions()),
			NullLogger<FfmpegLocator>.Instance);
		var ffmpeg = await locator.GetAsync(ct);
		Assert.SkipWhen(!ffmpeg.IsAvailable, "ffmpeg is not installed.");

		var good = Path.Combine(Path.GetTempPath(), $"verify-{Guid.NewGuid():N}-good.mkv");
		var truncated = Path.Combine(Path.GetTempPath(), $"verify-{Guid.NewGuid():N}-truncated.mkv");
		try
		{
			var encode = await processRunner.RunAsync(
				ffmpeg.FileName,
				[
					"-hide_banner", "-nostdin", "-v", "error", "-y",
					"-f", "lavfi", "-i", "testsrc2=d=10:s=320x180:r=24",
					"-f", "lavfi", "-i", "sine=d=10",
					"-c:v", "mpeg4", "-c:a", "ac3", good,
				],
				ct);
			Assert.SkipWhen(encode.ExitCode != 0 || !File.Exists(good), "This ffmpeg cannot make the sample file.");
			var bytes = await File.ReadAllBytesAsync(good, ct);
			await File.WriteAllBytesAsync(truncated, bytes.AsMemory(0, bytes.Length / 2), ct);
			var verifier = CreateVerifier(processRunner, locator);

			var goodResult = await verifier.VerifyAsync(good, 10, ct);
			var wrongLength = await verifier.VerifyAsync(good, 60, ct);
			var truncatedResult = await verifier.VerifyAsync(truncated, 10, ct);

			Assert.IsType<OutputFileGood>(goodResult.Value);
			Assert.StartsWith("Wrong length", Assert.IsType<OutputFileBad>(wrongLength.Value).Reason);
			Assert.IsType<OutputFileBad>(truncatedResult.Value);
		}
		finally
		{
			File.Delete(good);
			File.Delete(truncated);
		}
	}

	/// <summary>
	/// Cover art is a video stream of one frame at time 0. When the scan decoded it, ffmpeg reported that frame's
	/// time as the decoded length and every file with a poster was rejected as "only 0:00:00 … could be decoded".
	/// </summary>
	[Fact]
	public async Task RealFfmpegAcceptsAGoodFileWithCoverArt()
	{
		var ct = TestContext.Current.CancellationToken;
		var processRunner = new ProcessRunner();
		var locator = new FfmpegLocator(
			processRunner,
			Microsoft.Extensions.Options.Options.Create(new Sannel.Encoding.Manager.Web.Features.Interlace.Options.InterlaceOptions()),
			NullLogger<FfmpegLocator>.Instance);
		var ffmpeg = await locator.GetAsync(ct);
		Assert.SkipWhen(!ffmpeg.IsAvailable, "ffmpeg is not installed.");

		var cover = Path.Combine(Path.GetTempPath(), $"verify-{Guid.NewGuid():N}-cover.png");
		var file = Path.Combine(Path.GetTempPath(), $"verify-{Guid.NewGuid():N}-cover.mkv");
		try
		{
			var picture = await processRunner.RunAsync(
				ffmpeg.FileName,
				["-hide_banner", "-nostdin", "-v", "error", "-y", "-f", "lavfi", "-i", "color=red:s=320x180", "-frames:v", "1", cover],
				ct);
			var encode = await processRunner.RunAsync(
				ffmpeg.FileName,
				[
					"-hide_banner", "-nostdin", "-v", "error", "-y",
					"-f", "lavfi", "-i", "testsrc2=d=10:s=320x180:r=24",
					"-f", "lavfi", "-i", "sine=d=10",
					"-c:v", "mpeg4", "-c:a", "ac3",
					"-attach", cover, "-metadata:s:t", "mimetype=image/png", "-metadata:s:t", "filename=cover.png",
					file,
				],
				ct);
			Assert.SkipWhen(
				picture.ExitCode != 0 || encode.ExitCode != 0 || !File.Exists(file),
				"This ffmpeg cannot make the sample file.");

			var result = await CreateVerifier(processRunner, locator).VerifyAsync(file, 10, ct);

			Assert.IsType<OutputFileGood>(result.Value);
		}
		finally
		{
			File.Delete(cover);
			File.Delete(file);
		}
	}

	[Fact]
	public async Task NonZeroExitWithoutOutputIsBad()
	{
		var runner = CreateRunner(Header, scanErrors: string.Empty, scanExitCode: 1);

		var result = await CreateVerifier(runner).VerifyAsync(this._file, 5400, TestContext.Current.CancellationToken);

		Assert.Contains("exited with code 1", Assert.IsType<OutputFileBad>(result.Value).Reason);
	}

	[Fact]
	public async Task UnreadableHeaderIsBad()
	{
		var runner = CreateRunner("movie.mkv: Invalid data found when processing input", string.Empty);

		var result = await CreateVerifier(runner).VerifyAsync(this._file, 5400, TestContext.Current.CancellationToken);

		Assert.Contains("Invalid data found", Assert.IsType<OutputFileBad>(result.Value).Reason);
	}

	[Fact]
	public async Task ScanTimeoutIsBad()
	{
		var runner = CreateRunner(Header, string.Empty);
		runner.RunAsync(Arg.Any<string>(), Arg.Is<IEnumerable<string>>(a => a.Contains("null")), Arg.Any<CancellationToken>())
			.ThrowsAsync(new OperationCanceledException());

		var result = await CreateVerifier(runner).VerifyAsync(this._file, 5400, TestContext.Current.CancellationToken);

		Assert.Contains("did not finish", Assert.IsType<OutputFileBad>(result.Value).Reason);
	}

	[Fact]
	public async Task MissingAndEmptyFilesAreBadWithoutRunningFfmpeg()
	{
		var runner = CreateRunner(Header, string.Empty);
		var verifier = CreateVerifier(runner);

		var missing = await verifier.VerifyAsync(this._file + ".nope", 10, TestContext.Current.CancellationToken);
		File.WriteAllBytes(this._file, []);
		var empty = await verifier.VerifyAsync(this._file, 10, TestContext.Current.CancellationToken);

		Assert.Contains("does not exist", Assert.IsType<OutputFileBad>(missing.Value).Reason);
		Assert.Contains("empty", Assert.IsType<OutputFileBad>(empty.Value).Reason);
		Assert.Empty(runner.ReceivedCalls());
	}

	[Fact]
	public async Task MissingFfmpegIsNotAVerdictOnTheFile()
	{
		var locator = Substitute.For<IFfmpegLocator>();
		locator.GetAsync(Arg.Any<CancellationToken>())
			.Returns(new FfmpegInfo(false, false, "ffmpeg", string.Empty, "ffmpeg was not found."));

		var result = await CreateVerifier(CreateRunner(Header, string.Empty), locator).VerifyAsync(this._file, 10, TestContext.Current.CancellationToken);

		Assert.Equal("ffmpeg was not found.", Assert.IsType<OutputCheckUnavailable>(result.Value).Reason);
	}

	private static IProcessRunner CreateRunner(string header, string scanErrors, int scanExitCode = 0, string scanProgress = "")
	{
		var runner = Substitute.For<IProcessRunner>();
		runner.RunAsync(Arg.Any<string>(), Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
			.Returns(new ProcessResult { ExitCode = 1, StandardOutput = string.Empty, StandardError = header });
		runner.RunAsync(Arg.Any<string>(), Arg.Is<IEnumerable<string>>(a => a.Contains("null")), Arg.Any<CancellationToken>())
			.Returns(new ProcessResult { ExitCode = scanExitCode, StandardOutput = scanProgress, StandardError = scanErrors });
		return runner;
	}

	/// <summary>True when <paramref name="option"/> is in the arguments with <paramref name="value"/> right after it.</summary>
	private static bool ContainsInOrder(IEnumerable<string> args, string option, string value)
	{
		var list = args.ToList();
		var index = list.IndexOf(option);
		return index >= 0 && index + 1 < list.Count && list[index + 1] == value;
	}

	private static OutputFileVerifier CreateVerifier(IProcessRunner runner, IFfmpegLocator? locator = null)
	{
		if (locator is null)
		{
			locator = Substitute.For<IFfmpegLocator>();
			locator.GetAsync(Arg.Any<CancellationToken>())
				.Returns(new FfmpegInfo(true, true, "ffmpeg", "ffmpeg version 8", null));
		}

		return new OutputFileVerifier(
			runner,
			locator,
			Microsoft.Extensions.Options.Options.Create(new VerificationOptions()),
			NullLogger<OutputFileVerifier>.Instance);
	}

	public void Dispose() => File.Delete(this._file);
}
