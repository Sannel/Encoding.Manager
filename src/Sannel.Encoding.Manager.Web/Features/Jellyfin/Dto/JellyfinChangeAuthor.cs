namespace Sannel.Encoding.Manager.Web.Features.Jellyfin.Dto;

/// <summary>Who made a Jellyfin metadata change, for the change log.</summary>
public sealed record JellyfinChangeAuthor(string? DisplayName, string? ObjectId, string Via);
