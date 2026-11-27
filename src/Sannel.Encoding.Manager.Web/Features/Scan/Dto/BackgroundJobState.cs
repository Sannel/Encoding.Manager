namespace Sannel.Encoding.Manager.Web.Features.Scan.Dto;

/// <summary>State of a long-running background job (disc scan, menu inspection).</summary>
public enum BackgroundJobState
{
	/// <summary>Waiting in the disc work queue (another disc, or this disc's earlier work, is ahead of it).</summary>
	Queued,
	Running,
	Completed,
	Failed,
}
