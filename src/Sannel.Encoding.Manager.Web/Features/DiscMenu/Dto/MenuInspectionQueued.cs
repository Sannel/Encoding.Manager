namespace Sannel.Encoding.Manager.Web.Features.DiscMenu.Dto;

/// <summary>Waiting in the disc work queue (another disc, or this disc's scan, is ahead of it).</summary>
/// <param name="StartedAt">When the inspection was requested.</param>
/// <param name="QueuePosition">The disc's place in the disc work queue (0 = this disc is being worked on, N = N discs ahead).</param>
public sealed record MenuInspectionQueued(DateTimeOffset StartedAt, int? QueuePosition);
