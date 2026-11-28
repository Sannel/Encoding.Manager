using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace Sannel.Encoding.Manager.Web.Features.RunnerKeys.Components;

/// <summary>Confirms rotating or revoking a runner key.</summary>
public partial class RunnerKeyConfirmDialog : ComponentBase
{
	[CascadingParameter]
	private IMudDialogInstance MudDialog { get; set; } = default!;

	[Parameter]
	public string Message { get; set; } = string.Empty;

	[Parameter]
	public string? Warning { get; set; }

	[Parameter]
	public string ConfirmText { get; set; } = "Confirm";

	[Parameter]
	public Color ConfirmColor { get; set; } = Color.Warning;

	private void Confirm() => this.MudDialog.Close(DialogResult.Ok(true));

	private void Cancel() => this.MudDialog.Cancel();
}
