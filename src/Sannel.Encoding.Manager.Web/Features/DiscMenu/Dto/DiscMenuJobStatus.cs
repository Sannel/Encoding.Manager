namespace Sannel.Encoding.Manager.Web.Features.DiscMenu.Dto;

/// <summary>
/// Snapshot of a disc menu inspection: exactly one of the five states, each carrying only the data that state has
/// (a C# 15 union — <c>switch</c> over it is checked for exhaustiveness by the compiler).
/// </summary>
public union DiscMenuJobStatus(
	MenuInspectionQueued,
	MenuInspectionRunning,
	MenuInspectionCompleted,
	MenuInspectionFailed,
	MenuInspectionUnavailable);
