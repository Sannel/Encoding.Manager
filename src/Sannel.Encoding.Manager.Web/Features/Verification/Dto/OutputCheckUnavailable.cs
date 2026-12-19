namespace Sannel.Encoding.Manager.Web.Features.Verification.Dto;

/// <summary>The file could not be checked (ffmpeg is missing or would not start); it says nothing about the file.</summary>
/// <param name="Reason">Why the check could not run.</param>
public sealed record OutputCheckUnavailable(string Reason);
