namespace Sannel.Encoding.Manager.Web.Features.Verification.Options;

/// <summary>
/// Output verification settings (config section <c>Verification</c>). Verification itself is turned on by choosing a
/// library roots on the Settings page.
/// </summary>
public class VerificationOptions
{
	/// <summary>How many times a job is queued again to re-encode files that failed verification before it is failed.</summary>
	public int MaxRetries { get; set; } = 2;

	/// <summary>A file may differ from its expected length by this many seconds…</summary>
	public double DurationToleranceSeconds { get; set; } = 3;

	/// <summary>…or by this percentage of the expected length, whichever is larger.</summary>
	public double DurationTolerancePercent { get; set; } = 1;

	/// <summary>Longest the ffmpeg error scan (a full decode of the file) may run before the file is treated as bad.</summary>
	public int ScanTimeoutMinutes { get; set; } = 240;

	/// <summary>
	/// The line ffmpeg prints for every good Opus track in a Matroska file (HandBrake's included); always ignored.
	/// </summary>
	public const string HarmlessOpusError = "Error parsing Opus packet header";

	/// <summary>
	/// Extra texts: an ffmpeg error line containing one of them is not counted as an error
	/// (<see cref="HarmlessOpusError"/> never is).
	/// </summary>
	public string[] IgnoredErrors { get; set; } = [];

	/// <summary>How often the worker looks for files to verify when the queue is empty.</summary>
	public int PollIntervalSeconds { get; set; } = 15;
}
