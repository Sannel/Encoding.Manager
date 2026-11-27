using Sannel.Encoding.Manager.Web.Features.Scan.Dto;

namespace Sannel.Encoding.Manager.Web.Features.Scan.Services;

/// <summary>
/// Runs HandBrake disc scans in the background through the disc work queue (one disc at a time) so callers never
/// block for minutes, and de-duplicates concurrent scans of the same disc.
/// </summary>
public interface IBackgroundScanCoordinator
{
	/// <summary>
	/// Starts a scan of the disc (or joins one already queued or running) and waits up to <paramref name="maxWait"/>
	/// for it to finish. Returns the status at that point — Completed, Failed, or still Queued / Running.
	/// </summary>
	/// <exception cref="ArgumentException">The root label is unknown or the path escapes the root.</exception>
	Task<ScanJobStatus> StartOrGetAsync(string rootLabel, string relativePath, bool forceRescan, TimeSpan maxWait, CancellationToken ct = default);

	/// <summary>
	/// Starts a scan of the disc (or joins one already queued or running) and returns a task that completes with the
	/// final status (Completed or Failed). A new scan is queued before this method returns, so work the caller queues for
	/// the same disc right after runs after the scan.
	/// </summary>
	/// <exception cref="ArgumentException">The root label is unknown or the path escapes the root.</exception>
	Task<ScanJobStatus> StartOrJoin(string rootLabel, string relativePath, bool forceRescan);

	/// <summary>Returns the status of a scan started earlier, or null when none is known for the path.</summary>
	/// <exception cref="ArgumentException">The root label is unknown or the path escapes the root.</exception>
	ScanJobStatus? GetStatus(string rootLabel, string relativePath);
}
