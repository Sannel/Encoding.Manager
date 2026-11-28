namespace Sannel.Encoding.Manager.Web.Features.DiscMenu.Dto;

/// <summary>The inspection ran and failed.</summary>
/// <param name="StartedAt">When the inspection was requested.</param>
/// <param name="Error">What went wrong.</param>
public sealed record MenuInspectionFailed(DateTimeOffset StartedAt, string Error);
