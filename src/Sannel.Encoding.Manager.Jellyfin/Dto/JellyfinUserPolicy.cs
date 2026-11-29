namespace Sannel.Encoding.Manager.Jellyfin.Dto;

/// <summary>The parts of a Jellyfin user's policy this app reads.</summary>
public class JellyfinUserPolicy
{
	public bool IsAdministrator { get; set; }

	public bool IsDisabled { get; set; }
}
