namespace Sannel.Encoding.Runner.Features.Runner.Dto;

/// <summary>Response of <c>GET api/runner/me</c>: who this runner's API key belongs to.</summary>
public class RunnerIdentityResponse
{
	public string Name { get; set; } = string.Empty;

	public bool IsEnabled { get; set; }
}
