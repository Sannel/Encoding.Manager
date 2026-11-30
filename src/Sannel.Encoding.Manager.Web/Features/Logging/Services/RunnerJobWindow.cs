namespace Sannel.Encoding.Manager.Web.Features.Logging.Services;

/// <summary>When a runner worked on one encode job.</summary>
public readonly record struct RunnerJobWindow(Guid JobId, DateTimeOffset StartedAt, DateTimeOffset? CompletedAt);
