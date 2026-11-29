using Microsoft.AspNetCore.Components;

namespace Sannel.Encoding.Manager.Web.Features.Scan.Components;

/// <summary>The optional "Job name" input shown next to Add to Queue on every scan view.</summary>
public partial class JobNameField : ComponentBase
{
	[Parameter]
	public string? Value { get; set; }

	[Parameter]
	public EventCallback<string?> ValueChanged { get; set; }
}
