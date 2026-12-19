namespace Sannel.Encoding.Manager.Web.Features.Verification.Dto;

/// <summary>The file is missing, the wrong length, or corrupt, and has to be encoded again.</summary>
/// <param name="Reason">What is wrong with it.</param>
/// <param name="DurationSeconds">The length ffmpeg read from the file, when it could be read.</param>
public sealed record OutputFileBad(string Reason, double? DurationSeconds);
