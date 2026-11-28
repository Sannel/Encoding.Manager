namespace Sannel.Encoding.Manager.Web.Features.DiscMenu.Dto;

/// <summary>The menu probe is running for the disc.</summary>
/// <param name="StartedAt">When the inspection was requested.</param>
public sealed record MenuInspectionRunning(DateTimeOffset StartedAt);
