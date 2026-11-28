namespace Sannel.Encoding.Manager.Web.Features.DiscMenu.Dto;

/// <summary>Menu inspection cannot run on this host (feature disabled, probe or native library missing).</summary>
/// <param name="StartedAt">When the inspection was requested, or null when it was never started.</param>
/// <param name="Error">Why it is unavailable.</param>
public sealed record MenuInspectionUnavailable(DateTimeOffset? StartedAt, string Error);
