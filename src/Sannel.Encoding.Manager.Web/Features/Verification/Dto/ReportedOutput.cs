namespace Sannel.Encoding.Manager.Web.Features.Verification.Dto;

/// <summary>An encoded file as reported by the runner that wrote it.</summary>
/// <param name="TrackIndex">Index of the track in the job's tracks.</param>
/// <param name="Angle">Angle number (1-based).</param>
/// <param name="RelativePath">Path relative to the output root.</param>
/// <param name="ExpectedDurationSeconds">Length the file should have; 0 when not known (the length check is skipped).</param>
public sealed record ReportedOutput(int TrackIndex, int Angle, string RelativePath, double ExpectedDurationSeconds);
