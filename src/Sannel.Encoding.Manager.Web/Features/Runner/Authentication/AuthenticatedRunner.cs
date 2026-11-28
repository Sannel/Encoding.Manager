using System.Security.Claims;

namespace Sannel.Encoding.Manager.Web.Features.Runner.Authentication;

/// <summary>The runner a request was authenticated as (from its API key).</summary>
/// <param name="RunnerId">The runner's id.</param>
/// <param name="Name">The runner's name.</param>
/// <param name="KeyId">The id of the key that authenticated the request.</param>
public sealed record AuthenticatedRunner(Guid RunnerId, string Name, Guid KeyId)
{
	/// <summary>
	/// Reads the runner from a principal issued by <see cref="RunnerKeyAuthenticationHandler"/>, or null when the
	/// principal is not a runner.
	/// </summary>
	public static AuthenticatedRunner? FromPrincipal(ClaimsPrincipal principal)
	{
		var id = principal.FindFirst(RunnerKeyDefaults.RunnerIdClaim)?.Value;
		var name = principal.FindFirst(RunnerKeyDefaults.RunnerNameClaim)?.Value;
		var keyId = principal.FindFirst(RunnerKeyDefaults.KeyIdClaim)?.Value;
		return Guid.TryParse(id, out var runnerId) && !string.IsNullOrEmpty(name) && Guid.TryParse(keyId, out var key)
			? new AuthenticatedRunner(runnerId, name, key)
			: null;
	}
}
