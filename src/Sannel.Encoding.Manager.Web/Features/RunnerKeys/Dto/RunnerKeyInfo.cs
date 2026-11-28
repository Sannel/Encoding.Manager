namespace Sannel.Encoding.Manager.Web.Features.RunnerKeys.Dto;

/// <summary>A runner and its API key metadata for the Runner Keys page. Never contains the key itself.</summary>
public class RunnerKeyInfo
{
	public required Guid RunnerId { get; init; }

	public required string Name { get; init; }

	public bool IsEnabled { get; init; }

	public DateTimeOffset? LastSeenAt { get; init; }

	/// <summary>First characters of the key, or null when the runner has no key.</summary>
	public string? KeyPrefix { get; init; }

	public DateTimeOffset? KeyCreatedAt { get; init; }

	public string? KeyCreatedBy { get; init; }

	public DateTimeOffset? KeyLastUsedAt { get; init; }

	public bool HasKey => this.KeyPrefix is not null;
}
