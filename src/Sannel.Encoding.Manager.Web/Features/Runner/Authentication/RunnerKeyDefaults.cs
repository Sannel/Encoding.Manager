namespace Sannel.Encoding.Manager.Web.Features.Runner.Authentication;

/// <summary>Constants for runner API key authentication.</summary>
public static class RunnerKeyDefaults
{
	/// <summary>Authentication scheme name. Used only by <see cref="Policy"/>; never a default scheme.</summary>
	public const string Scheme = "RunnerKey";

	/// <summary>Authorization policy on the runner endpoints (runner API, log ingestion).</summary>
	public const string Policy = "RunnerApi";

	/// <summary>Every runner key starts with this prefix ("Sannel Encoding Runner").</summary>
	public const string KeyPrefix = "ser_";

	/// <summary>Claim holding the authenticated runner's id.</summary>
	public const string RunnerIdClaim = "runner_id";

	/// <summary>Claim holding the authenticated runner's name.</summary>
	public const string RunnerNameClaim = "runner_name";

	/// <summary>Claim holding the id of the key that authenticated the request.</summary>
	public const string KeyIdClaim = "runner_key_id";
}
