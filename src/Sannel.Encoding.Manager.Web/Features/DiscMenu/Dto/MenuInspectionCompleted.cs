using Sannel.Encoding.Manager.DiscMenu.Model;

namespace Sannel.Encoding.Manager.Web.Features.DiscMenu.Dto;

/// <summary>The disc's menus were mapped and screenshotted.</summary>
/// <param name="StartedAt">When the inspection was requested (or cached).</param>
/// <param name="Map">The menu map.</param>
/// <param name="ScreenshotFolder">Absolute folder holding the menu screenshots.</param>
public sealed record MenuInspectionCompleted(DateTimeOffset StartedAt, DiscMenuMap Map, string ScreenshotFolder);
