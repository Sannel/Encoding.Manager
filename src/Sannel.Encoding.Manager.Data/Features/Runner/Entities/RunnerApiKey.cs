namespace Sannel.Encoding.Manager.Web.Features.Runner.Entities;

/// <summary>
/// The API key a runner authenticates with (<c>Authorization: Bearer ser_…</c>). One per runner. Only a SHA-256 hash of
/// the key is stored; the plaintext is shown once when generated and never persisted.
/// </summary>
public class RunnerApiKey
{
	public Guid Id { get; set; } = Guid.NewGuid();

	/// <summary>The runner this key belongs to. Unique — one active key per runner.</summary>
	public Guid RunnerId { get; set; }

	/// <summary>Lower-case hex SHA-256 of the full key. Unique; used for lookup during authentication.</summary>
	public string KeyHash { get; set; } = string.Empty;

	/// <summary>First characters of the key (e.g. <c>ser_Ab12C</c>) for display and logs.</summary>
	public string KeyPrefix { get; set; } = string.Empty;

	public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

	/// <summary>Display name of the user who generated the key.</summary>
	public string? CreatedBy { get; set; }

	/// <summary>Last successful authentication with this key (updated at most once per minute).</summary>
	public DateTimeOffset? LastUsedAt { get; set; }
}
