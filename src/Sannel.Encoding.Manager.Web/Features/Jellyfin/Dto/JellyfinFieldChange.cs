using System.Text.Json.Nodes;

namespace Sannel.Encoding.Manager.Web.Features.Jellyfin.Dto;

/// <summary>One metadata field that changed: its Jellyfin property name and the JSON values before and after.</summary>
public sealed record JellyfinFieldChange(string Field, JsonNode? OldValue, JsonNode? NewValue);
