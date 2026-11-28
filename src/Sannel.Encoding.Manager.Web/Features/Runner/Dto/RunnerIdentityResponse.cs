namespace Sannel.Encoding.Manager.Web.Features.Runner.Dto;

/// <summary>Response of <c>GET api/runner/me</c>: who the runner key belongs to.</summary>
public class RunnerIdentityResponse
{
	/// <summary>The runner's name (as set on the Runner Keys page).</summary>
	public required string Name { get; init; }

	public bool IsEnabled { get; init; }
}
