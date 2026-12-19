namespace Sannel.Encoding.Manager.Web.Features.Verification.Dto;

/// <summary>The file has the expected length and decoded without errors.</summary>
/// <param name="DurationSeconds">The length ffmpeg read from the file.</param>
public sealed record OutputFileGood(double DurationSeconds);
