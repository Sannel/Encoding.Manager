using System.ComponentModel;

namespace Sannel.Encoding.Manager.Web.Features.Jellyfin.Dto;

/// <summary>One cast/crew entry for <see cref="JellyfinItemChanges.People"/>.</summary>
public class JellyfinPersonEdit
{
	[Description("Person's name.")]
	public string Name { get; set; } = string.Empty;

	[Description("Character name (actors) or job.")]
	public string? Role { get; set; }

	[Description("PersonKind: Actor, Director, Writer, Producer, GuestStar, Composer, Creator, … (default Actor).")]
	public string? Type { get; set; }
}
