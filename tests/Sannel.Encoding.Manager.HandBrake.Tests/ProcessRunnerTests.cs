using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Sannel.Encoding.Manager.HandBrake.Tests;

/// <summary>Runs real child processes through <see cref="ProcessRunner"/> (uses /bin/sh, so Unix only).</summary>
public class ProcessRunnerTests
{
	private readonly ProcessRunner _runner = new();

	[Fact]
	public async Task RunAsyncCapturesBothStreamsAndTheExitCode()
	{
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses /bin/sh.");

		var result = await this._runner.RunAsync("sh", ["-c", "echo out; echo err >&2; exit 3"], TestContext.Current.CancellationToken);

		Assert.Equal(3, result.ExitCode);
		Assert.Null(result.Signal);
		Assert.Equal("out", result.StandardOutput.Trim());
		Assert.Equal("err", result.StandardError.Trim());
		Assert.Equal("exited with code 3", result.ExitDescription);
	}

	[Fact]
	public async Task LineCallbackGetsStdoutLinesAndStderrIsCollected()
	{
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses /bin/sh.");
		var lines = new List<string>();

		var result = await this._runner.RunWithLineCallbackAsync(
			"sh", ["-c", "echo one; echo oops >&2; echo two"], lines.Add, TestContext.Current.CancellationToken);

		Assert.Equal(["one", "two"], lines);
		Assert.Equal("oops", result.StandardError.Trim());
		Assert.Equal(0, result.ExitCode);
	}

	[Fact]
	public async Task ASignalledProcessIsReportedAsSuch()
	{
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses /bin/sh.");

		var result = await this._runner.RunAsync("sh", ["-c", "kill -TERM $$"], TestContext.Current.CancellationToken);

		Assert.Equal(PosixSignal.SIGTERM, result.Signal);
		Assert.Equal("was stopped by SIGTERM", result.ExitDescription);
	}

	[Fact]
	public async Task CancellingAStreamingProcessStopsItWithSigint()
	{
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses /bin/sh.");
		var marker = Path.Combine(Path.GetTempPath(), "pr-sigint-" + Guid.NewGuid().ToString("N"));
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		var started = new TaskCompletionSource();

		// The script records that it received SIGINT (graceful stop) before exiting.
		var run = this._runner.RunWithLineCallbackAsync(
			"sh",
			["-c", $"trap 'touch {marker}; exit 0' INT; echo ready; while true; do sleep 0.1; done"],
			line =>
			{
				if (line == "ready")
				{
					started.TrySetResult();
				}
			},
			cts.Token);

		await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
		var stopwatch = Stopwatch.StartNew();
		await cts.CancelAsync();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
		Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(8), $"Stopping took {stopwatch.Elapsed}.");
		Assert.True(File.Exists(marker), "The process did not receive SIGINT.");
		File.Delete(marker);
	}
}
