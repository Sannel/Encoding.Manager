namespace Sannel.Encoding.Manager.Web.Features.Runner.Services;

/// <summary>Whether a queue item belongs to a given runner.</summary>
public enum JobOwnership
{
	/// <summary>The item is assigned to this runner.</summary>
	Owned,

	/// <summary>The item does not exist (e.g. deleted while the runner worked on it).</summary>
	NotFound,

	/// <summary>The item exists but is not assigned to this runner.</summary>
	OtherRunner,
}
