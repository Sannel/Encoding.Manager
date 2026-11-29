namespace Sannel.Encoding.Manager.Jellyfin.Dto;

public class JellyfinUser
{
	public string Id { get; set; } = string.Empty;
	public string Name { get; set; } = string.Empty;
	public JellyfinUserPolicy? Policy { get; set; }
}
