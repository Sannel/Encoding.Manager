using System.Security.Claims;
using Sannel.Encoding.Manager.Web.Features.Runner.Authentication;
using Sannel.Encoding.Manager.Web.Features.RunnerKeys.Dto;

namespace Sannel.Encoding.Manager.Web.Features.RunnerKeys.Services;

/// <summary>Creates runners, issues their API keys, and authenticates keys.</summary>
public interface IRunnerKeyService
{
	/// <summary>All runners with their key metadata, ordered by name.</summary>
	Task<IReadOnlyList<RunnerKeyInfo>> ListAsync(CancellationToken ct = default);

	/// <summary>Creates a runner and its first key.</summary>
	/// <exception cref="ArgumentException">The name is empty, too long, or contains control characters.</exception>
	/// <exception cref="InvalidOperationException">A runner with that name already exists.</exception>
	Task<GeneratedRunnerKey> CreateRunnerAsync(string name, ClaimsPrincipal createdBy, CancellationToken ct = default);

	/// <summary>Issues a new key for the runner (replacing any existing key, which stops working at once).</summary>
	/// <exception cref="KeyNotFoundException">The runner does not exist.</exception>
	Task<GeneratedRunnerKey> RotateAsync(Guid runnerId, ClaimsPrincipal createdBy, CancellationToken ct = default);

	/// <summary>Deletes the runner's key. The runner row and its history are kept. Returns false when it had none.</summary>
	Task<bool> RevokeAsync(Guid runnerId, CancellationToken ct = default);

	/// <summary>The runner a raw key belongs to, or null when the key is unknown or revoked.</summary>
	Task<AuthenticatedRunner?> FindByKeyAsync(string rawKey, CancellationToken ct = default);

	/// <summary>Records that the key was used (at most once per minute per key).</summary>
	Task TouchLastUsedAsync(Guid keyId, CancellationToken ct = default);
}
