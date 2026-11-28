using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using Sannel.Encoding.Manager.Web.Features.RunnerKeys.Dto;
using Sannel.Encoding.Manager.Web.Features.Shared.Services;

namespace Sannel.Encoding.Manager.Web.Features.RunnerKeys.Components;

/// <summary>Shows a freshly generated runner key once, with copy buttons and ready-to-paste runner setup.</summary>
public partial class RunnerKeyRevealCard : ComponentBase
{
	private static readonly JsonSerializerOptions _indented = new() { WriteIndented = true };

	[Inject]
	private IJSRuntime JS { get; set; } = default!;

	[Inject]
	private ISnackbar Snackbar { get; set; } = default!;

	[Parameter]
	[EditorRequired]
	public GeneratedRunnerKey Generated { get; set; } = default!;

	/// <summary>The server's base URL (what the runner uses as <c>Runner:ServiceBaseUrl</c>).</summary>
	[Parameter]
	[EditorRequired]
	public string ServerUrl { get; set; } = string.Empty;

	[Parameter]
	public EventCallback OnDismiss { get; set; }

	private string ConfigureCommand =>
		"# Windows / Linux package\nSannel.Encoding.Runner configure\n# Container\npodman compose run --rm runner configure";

	private string JsonSnippet => new JsonObject
	{
		["Runner"] = new JsonObject
		{
			["ServiceBaseUrl"] = this.ServerUrl,
			["ApiKey"] = this.Generated.Key,
		},
	}.ToJsonString(_indented);

	private string EnvSnippet => $"Runner__ServiceBaseUrl={this.ServerUrl}\nRunner__ApiKey={this.Generated.Key}";

	private async Task CopyAsync(string text, string message)
	{
		if (await this.JS.TryCopyToClipboardAsync(text))
		{
			this.Snackbar.Add(message, Severity.Success);
		}
		else
		{
			this.Snackbar.Add("Could not copy; select the text and copy it manually.", Severity.Warning);
		}
	}
}
