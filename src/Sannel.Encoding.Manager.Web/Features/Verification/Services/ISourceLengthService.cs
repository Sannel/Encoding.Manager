using Sannel.Encoding.Manager.Web.Features.Queue.Entities;

namespace Sannel.Encoding.Manager.Web.Features.Verification.Services;

/// <summary>
/// Works out, on the server, how long a job's encoded track should be by looking at its source: the media file
/// itself, or the server's own scan of the disc.
/// </summary>
public interface ISourceLengthService
{
	/// <summary>
	/// The expected length in seconds of the file encoded from track <paramref name="trackIndex"/> of
	/// <paramref name="job"/>. Null when the server cannot tell (the source is not reachable from the server, the disc
	/// was never scanned here, ffmpeg is missing).
	/// </summary>
	Task<double?> GetExpectedSecondsAsync(EncodeQueueItem job, int trackIndex, CancellationToken ct = default);
}
