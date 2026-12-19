using System.Globalization;
using Microsoft.Extensions.Options;
using Sannel.Encoding.Manager.HandBrake;
using Sannel.Encoding.Manager.Web.Features.Interlace.Services;
using Sannel.Encoding.Manager.Web.Features.Verification.Dto;
using Sannel.Encoding.Manager.Web.Features.Verification.Options;

namespace Sannel.Encoding.Manager.Web.Features.Verification.Services;

/// <inheritdoc />
public sealed class OutputFileVerifier : IOutputFileVerifier
{
	/// <summary>Reading a file's header is quick; anything longer means a hung share.</summary>
	private static readonly TimeSpan _headerTimeout = TimeSpan.FromMinutes(2);

	/// <summary>How many of ffmpeg's error lines are kept in the reason.</summary>
	private const int MaxErrorLines = 5;

	private readonly IProcessRunner _runner;
	private readonly IFfmpegLocator _locator;
	private readonly VerificationOptions _options;
	private readonly ILogger<OutputFileVerifier> _logger;

	public OutputFileVerifier(
		IProcessRunner runner,
		IFfmpegLocator locator,
		IOptions<VerificationOptions> options,
		ILogger<OutputFileVerifier> logger)
	{
		this._runner = runner;
		this._locator = locator;
		this._options = options.Value;
		this._logger = logger;
	}

	/// <inheritdoc />
	public async Task<OutputCheckResult> VerifyAsync(string filePath, double expectedDurationSeconds, CancellationToken ct = default)
	{
		var file = new FileInfo(filePath);
		if (!file.Exists)
		{
			return new OutputFileBad("The file does not exist.", null);
		}

		if (file.Length == 0)
		{
			return new OutputFileBad("The file is empty.", null);
		}

		var ffmpeg = await this._locator.GetAsync(ct);
		if (!ffmpeg.IsAvailable)
		{
			return new OutputCheckUnavailable(ffmpeg.Problem ?? "ffmpeg is not available.");
		}

		// 1. Length. ffmpeg prints the input's duration while failing for lack of an output: no ffprobe needed.
		ProcessResult? header;
		try
		{
			header = await this.RunAsync(ffmpeg.FileName, ["-hide_banner", "-nostdin", "-i", filePath], _headerTimeout, ct);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			this._logger.LogWarning(ex, "Output verification could not run ffmpeg");
			return new OutputCheckUnavailable($"ffmpeg could not be started: {ex.Message}");
		}

		if (header is null)
		{
			return new OutputFileBad("Timed out reading the file's header.", null);
		}

		if (IdetParser.ParseDuration(header.StandardError) is not { } duration)
		{
			return new OutputFileBad($"The file's length could not be read: {LastLine(header.StandardError)}", null);
		}

		var actual = duration.TotalSeconds;
		if (expectedDurationSeconds > 0)
		{
			if (Math.Abs(actual - expectedDurationSeconds) > this.AllowedDifference(expectedDurationSeconds))
			{
				return new OutputFileBad(
					$"Wrong length: {Format(actual)} instead of {Format(expectedDurationSeconds)}.",
					actual);
			}
		}

		// 2. Errors: decode every video and audio stream and report anything ffmpeg complains about. The progress
		// report on stdout says how much actually decoded: a truncated file can still carry its full length in the header.
		// "V" (not "v") leaves out attached pictures: a cover-art stream is one frame at time 0, and ffmpeg then
		// reports that frame's time as the output time, which made every file with cover art look 0 seconds long.
		// The decoded frames keep the file's own timestamps ("passthrough", in the input's time base): by default ffmpeg
		// re-times them to the frame rate, and for HandBrake's millisecond timestamps at 59.94 fps that rounding gives
		// neighbouring frames the same time, which ffmpeg then reports thousands of times as "non monotonically
		// increasing dts to muxer" in a file that is fine.
		string[] scanArgs =
		[
			"-hide_banner", "-nostdin", "-v", "error",
			"-i", filePath,
			"-map", "0:V?", "-map", "0:a?",
			"-fps_mode", "passthrough", "-enc_time_base:v", "demux",
			"-f", "null",
			"-progress", "pipe:1", "-nostats", "-stats_period", "30",
			"-",
		];
		var scanTimeout = TimeSpan.FromMinutes(Math.Max(1, this._options.ScanTimeoutMinutes));
		ProcessResult? scan;
		try
		{
			scan = await this.RunAsync(ffmpeg.FileName, scanArgs, scanTimeout, ct);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			this._logger.LogWarning(ex, "Output verification could not run ffmpeg");
			return new OutputCheckUnavailable($"ffmpeg could not be started: {ex.Message}");
		}

		if (scan is null)
		{
			return new OutputFileBad($"The error scan did not finish within {scanTimeout.TotalMinutes:0} minutes.", actual);
		}

		var errors = this.RealErrors(scan.StandardError);
		if (errors.Count > 0)
		{
			var shown = string.Join(" | ", errors.Take(MaxErrorLines));
			var more = errors.Count > MaxErrorLines ? $" (+{errors.Count - MaxErrorLines} more)" : string.Empty;
			return new OutputFileBad($"ffmpeg found errors: {shown}{more}", actual);
		}

		if (scan.ExitCode != 0)
		{
			return new OutputFileBad($"ffmpeg could not decode the file ({scan.ExitDescription}).", actual);
		}

		// Without a source length the file is still held to its own header: a cut-off file decodes to less than it claims.
		var reference = expectedDurationSeconds > 0 ? expectedDurationSeconds : actual;
		if (reference > 0
			&& ParseDecodedSeconds(scan.StandardOutput) is { } decoded
			&& Math.Abs(decoded - reference) > this.AllowedDifference(reference))
		{
			return new OutputFileBad(
				$"Wrong length: only {Format(decoded)} of {Format(reference)} could be decoded.",
				decoded);
		}

		return new OutputFileGood(actual);
	}

	private double AllowedDifference(double expectedDurationSeconds) =>
		Math.Max(
			this._options.DurationToleranceSeconds,
			expectedDurationSeconds * this._options.DurationTolerancePercent / 100.0);

	/// <summary>
	/// ffmpeg's error lines without the ones known to be harmless (<see cref="VerificationOptions.IgnoredErrors"/>),
	/// and without the "Last message repeated" line that follows a harmless one.
	/// </summary>
	private List<string> RealErrors(string stderr)
	{
		List<string> errors = [];
		var previousIgnored = false;
		foreach (var line in stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			var ignored = line.StartsWith("Last message repeated", StringComparison.OrdinalIgnoreCase)
				? previousIgnored
				: line.Contains(VerificationOptions.HarmlessOpusError, StringComparison.OrdinalIgnoreCase)
					|| this._options.IgnoredErrors.Any(i => !string.IsNullOrWhiteSpace(i) && line.Contains(i, StringComparison.OrdinalIgnoreCase));
			if (!ignored)
			{
				errors.Add(line);
			}

			previousIgnored = ignored;
		}

		return errors;
	}

	/// <summary>The last <c>out_time_us=</c> of ffmpeg's <c>-progress</c> report, in seconds: how much was decoded.</summary>
	internal static double? ParseDecodedSeconds(string progress)
	{
		const string key = "out_time_us=";
		var index = progress.LastIndexOf(key, StringComparison.Ordinal);
		if (index < 0)
		{
			return null;
		}

		var value = progress.AsSpan(index + key.Length);
		var end = value.IndexOfAny('\r', '\n');
		return long.TryParse(end < 0 ? value : value[..end], NumberStyles.Integer, CultureInfo.InvariantCulture, out var microseconds)
			&& microseconds >= 0
				? microseconds / 1_000_000.0
				: null;
	}

	/// <summary>Runs ffmpeg; null when it timed out. Caller cancellation and start failures propagate.</summary>
	private async Task<ProcessResult?> RunAsync(string ffmpeg, IReadOnlyList<string> args, TimeSpan timeout, CancellationToken ct)
	{
		using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		timeoutCts.CancelAfter(timeout);
		try
		{
			return await this._runner.RunAsync(ffmpeg, args, timeoutCts.Token);
		}
		catch (OperationCanceledException) when (!ct.IsCancellationRequested)
		{
			return null;
		}
	}

	private static string LastLine(string text) =>
		text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault()
		?? "ffmpeg printed nothing.";

	internal static string Format(double seconds) =>
		TimeSpan.FromSeconds(Math.Round(seconds)).ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture);
}
