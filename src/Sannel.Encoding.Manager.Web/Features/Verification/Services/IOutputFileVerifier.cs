using Sannel.Encoding.Manager.Web.Features.Verification.Dto;

namespace Sannel.Encoding.Manager.Web.Features.Verification.Services;

/// <summary>Checks one encoded file with ffmpeg: its length first, then a full decode looking for errors.</summary>
public interface IOutputFileVerifier
{
	/// <param name="filePath">Absolute path of the encoded file.</param>
	/// <param name="expectedDurationSeconds">Length the file should have; 0 or less skips the length check.</param>
	/// <param name="ct">Cancels the check (the exception propagates; it is not a verdict on the file).</param>
	Task<OutputCheckResult> VerifyAsync(string filePath, double expectedDurationSeconds, CancellationToken ct = default);
}
