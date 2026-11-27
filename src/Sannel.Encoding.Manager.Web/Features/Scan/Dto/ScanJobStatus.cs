using Sannel.Encoding.Manager.HandBrake;

namespace Sannel.Encoding.Manager.Web.Features.Scan.Dto;

/// <summary>Snapshot of a background HandBrake disc scan.</summary>
public class ScanJobStatus
{
	public required BackgroundJobState State { get; init; }

	/// <summary>The physical path being scanned.</summary>
	public required string PhysicalPath { get; init; }

	/// <summary>When the scan was requested.</summary>
	public required DateTimeOffset StartedAt { get; init; }

	/// <summary>
	/// While <see cref="State"/> is <see cref="BackgroundJobState.Queued"/>: the disc's place in the disc work queue
	/// (0 = this disc is being worked on, N = N other discs ahead).
	/// </summary>
	public int? QueuePosition { get; init; }

	public DateTimeOffset? CompletedAt { get; init; }

	/// <summary>The scan result when <see cref="State"/> is <see cref="BackgroundJobState.Completed"/>.</summary>
	public HandBrakeScanResult? Result { get; init; }

	/// <summary>The failure message when <see cref="State"/> is <see cref="BackgroundJobState.Failed"/>.</summary>
	public string? Error { get; init; }
}
