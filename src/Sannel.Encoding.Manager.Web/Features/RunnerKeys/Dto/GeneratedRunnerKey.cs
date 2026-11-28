namespace Sannel.Encoding.Manager.Web.Features.RunnerKeys.Dto;

/// <summary>A freshly generated runner API key. <see cref="Key"/> is returned once and never stored.</summary>
public class GeneratedRunnerKey
{
	public required Guid RunnerId { get; init; }

	public required string RunnerName { get; init; }

	/// <summary>The plaintext key (<c>ser_…</c>).</summary>
	public required string Key { get; init; }

	public required string KeyPrefix { get; init; }
}
