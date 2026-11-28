using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;
using Sannel.Encoding.Manager.Web.Features.RunnerKeys.Services;

namespace Sannel.Encoding.Manager.Web.Features.RunnerKeys.Components;

/// <summary>Asks for a new runner's name. Returns the trimmed name as the dialog result.</summary>
public partial class CreateRunnerDialog : ComponentBase
{
	private const int MaxLength = RunnerKeyService.MaxNameLength;

	[CascadingParameter]
	private IMudDialogInstance MudDialog { get; set; } = default!;

	private string? _name;
	private string? _error;

	private void Submit()
	{
		try
		{
			this.MudDialog.Close(DialogResult.Ok(RunnerKeyService.ValidateName(this._name)));
		}
		catch (ArgumentException ex)
		{
			this._error = ex.Message;
		}
	}

	private void OnKeyDown(KeyboardEventArgs e)
	{
		this._error = null;
		if (e.Key == "Enter" && !string.IsNullOrWhiteSpace(this._name))
		{
			this.Submit();
		}
	}

	private void Cancel() => this.MudDialog.Cancel();
}
