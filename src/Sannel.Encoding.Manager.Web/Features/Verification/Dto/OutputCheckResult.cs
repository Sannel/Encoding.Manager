namespace Sannel.Encoding.Manager.Web.Features.Verification.Dto;

/// <summary>Outcome of verifying one encoded file: exactly one of the three cases (a C# 15 union).</summary>
public union OutputCheckResult(
	OutputFileGood,
	OutputFileBad,
	OutputCheckUnavailable);
