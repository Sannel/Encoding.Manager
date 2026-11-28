namespace Sannel.Encoding.Runner.Features.Runner.Options;

/// <summary>Configuration for the encoding runner service.</summary>
public class RunnerOptions
{
	/// <summary>Base URL of the web app API (e.g. "https://encoding.example.com").</summary>
	public string ServiceBaseUrl { get; set; } = string.Empty;

	/// <summary>
	/// The runner's API key (<c>ser_…</c>) from the server's Runner Keys page, sent as <c>Authorization: Bearer</c>.
	/// The key also identifies the runner: its name comes from the server. Store it encrypted with <c>configure</c>.
	/// </summary>
	public string ApiKey { get; set; } = string.Empty;

	/// <summary>Seconds between poll cycles.</summary>
	public int PollIntervalSeconds { get; set; } = 60;
}
