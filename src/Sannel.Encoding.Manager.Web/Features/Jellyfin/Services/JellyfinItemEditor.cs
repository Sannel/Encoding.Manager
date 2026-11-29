using System.Globalization;
using System.Text.Json.Nodes;
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Dto;

namespace Sannel.Encoding.Manager.Web.Features.Jellyfin.Services;

/// <summary>
/// Applies <see cref="JellyfinItemChanges"/> to a Jellyfin item's full BaseItemDto JSON and reports what changed.
/// Jellyfin's POST /Items/{id} copies the editable fields from the body, so edits are made on the complete item that
/// GET /Items/{id} returned and every untouched field is sent back exactly as it was.
/// </summary>
public static class JellyfinItemEditor
{
	/// <summary>The MetadataField values Jellyfin accepts in LockedFields.</summary>
	public static readonly IReadOnlyList<string> LockableFields =
		["Cast", "Genres", "ProductionLocations", "Studios", "Tags", "Name", "Overview", "Runtime", "OfficialRating"];

	private static readonly string[] DaysOfWeek =
		["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];

	/// <summary>Editable scalar and list properties, by their Jellyfin (and <see cref="JellyfinItemChanges"/>) name.</summary>
	private static readonly HashSet<string> ClearableFields = new(StringComparer.OrdinalIgnoreCase)
	{
		"OriginalTitle", "ForcedSortName", "Overview", "Taglines", "Genres", "Tags", "Studios", "People",
		"ProductionLocations", "ProductionYear", "PremiereDate", "EndDate", "OfficialRating", "CustomRating",
		"CommunityRating", "CriticRating", "IndexNumber", "IndexNumberEnd", "ParentIndexNumber", "LockedFields",
		"Status", "AirTime", "AirDays", "DisplayOrder", "PreferredMetadataLanguage", "PreferredMetadataCountryCode",
	};

	/// <summary>List-valued properties: cleared to [] rather than null.</summary>
	private static readonly HashSet<string> ListFields = new(StringComparer.OrdinalIgnoreCase)
	{
		"Taglines", "Genres", "Tags", "Studios", "People", "ProductionLocations", "LockedFields", "AirDays",
	};

	/// <summary>Context and editable properties shown by <see cref="ToView"/>.</summary>
	private static readonly string[] ViewFields =
	[
		"Id", "Name", "Type", "Path", "IsFolder", "ParentId", "SeriesName", "SeriesId", "SeasonName", "SeasonId",
		"ChildCount", "RecursiveItemCount", "RunTimeTicks", "DateCreated", "DateLastSaved",
		"OriginalTitle", "SortName", "ForcedSortName", "Overview", "Taglines", "Genres", "Tags", "Studios", "People",
		"ProductionLocations", "ProductionYear", "PremiereDate", "EndDate", "OfficialRating", "CustomRating",
		"CommunityRating", "CriticRating", "IndexNumber", "IndexNumberEnd", "ParentIndexNumber", "ProviderIds",
		"ExternalUrls", "LockedFields", "LockData", "Status", "AirTime", "AirDays", "DisplayOrder",
		"PreferredMetadataLanguage", "PreferredMetadataCountryCode",
	];

	/// <summary>
	/// Applies <paramref name="changes"/> to <paramref name="item"/> in place. Returns the fields that actually changed and
	/// any validation errors; when there are errors the item must not be saved.
	/// </summary>
	public static (IReadOnlyList<JellyfinFieldChange> Changes, IReadOnlyList<string> Errors) Apply(JsonObject item, JellyfinItemChanges changes)
	{
		var errors = new List<string>();
		var updates = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);

		void Set(string field, JsonNode? value) => updates[field] = value;

		if (changes.Name is { } name)
		{
			if (string.IsNullOrWhiteSpace(name))
			{
				errors.Add("Name cannot be blank.");
			}
			else
			{
				Set("Name", name.Trim());
			}
		}

		SetString("OriginalTitle", changes.OriginalTitle);
		SetString("ForcedSortName", changes.ForcedSortName);
		SetString("Overview", changes.Overview);
		SetString("OfficialRating", changes.OfficialRating);
		SetString("CustomRating", changes.CustomRating);
		SetString("Status", changes.Status);
		SetString("AirTime", changes.AirTime);
		SetString("DisplayOrder", changes.DisplayOrder);
		SetString("PreferredMetadataLanguage", changes.PreferredMetadataLanguage);
		SetString("PreferredMetadataCountryCode", changes.PreferredMetadataCountryCode);

		SetList("Taglines", changes.Taglines);
		SetList("Genres", changes.Genres);
		SetList("Tags", changes.Tags);
		SetList("ProductionLocations", changes.ProductionLocations);

		if (changes.Studios is { } studios)
		{
			Set("Studios", BuildStudios(item["Studios"] as JsonArray, studios));
		}

		if (changes.People is { } people)
		{
			Set("People", BuildPeople(item["People"] as JsonArray, people, errors));
		}

		if (changes.ProductionYear is { } year)
		{
			if (year is < 1800 or > 2200)
			{
				errors.Add($"ProductionYear {year} is not a plausible year.");
			}
			else
			{
				Set("ProductionYear", year);
			}
		}

		SetDate("PremiereDate", changes.PremiereDate);
		SetDate("EndDate", changes.EndDate);

		if (changes.CommunityRating is { } community)
		{
			if (community is < 0 or > 10)
			{
				errors.Add("CommunityRating must be between 0 and 10.");
			}
			else
			{
				Set("CommunityRating", Math.Round((double)community, 2));
			}
		}

		if (changes.CriticRating is { } critic)
		{
			if (critic is < 0 or > 100)
			{
				errors.Add("CriticRating must be between 0 and 100.");
			}
			else
			{
				Set("CriticRating", Math.Round((double)critic, 2));
			}
		}

		SetNonNegative("IndexNumber", changes.IndexNumber);
		SetNonNegative("IndexNumberEnd", changes.IndexNumberEnd);
		SetNonNegative("ParentIndexNumber", changes.ParentIndexNumber);

		if (changes.ProviderIds is { Count: > 0 } providerIds)
		{
			var merged = item["ProviderIds"] is JsonObject existing ? (JsonObject)existing.DeepClone() : [];
			foreach (var (key, value) in providerIds)
			{
				if (string.IsNullOrWhiteSpace(key))
				{
					errors.Add("ProviderIds keys cannot be blank.");
					continue;
				}

				var existingKey = merged.Select(p => p.Key).FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) ?? key.Trim();
				if (string.IsNullOrWhiteSpace(value))
				{
					merged.Remove(existingKey);
				}
				else
				{
					merged[existingKey] = value.Trim();
				}
			}

			Set("ProviderIds", merged);
		}

		if (changes.LockedFields is { } locked)
		{
			var normalized = new JsonArray();
			foreach (var field in locked.Distinct(StringComparer.OrdinalIgnoreCase))
			{
				var match = LockableFields.FirstOrDefault(f => string.Equals(f, field?.Trim(), StringComparison.OrdinalIgnoreCase));
				if (match is null)
				{
					errors.Add($"LockedFields: '{field}' can't be locked. Allowed: {string.Join(", ", LockableFields)}.");
				}
				else
				{
					normalized.Add(match);
				}
			}

			Set("LockedFields", normalized);
		}

		if (changes.LockData is { } lockData)
		{
			Set("LockData", lockData);
		}

		if (changes.AirDays is { } airDays)
		{
			var days = new JsonArray();
			foreach (var day in airDays)
			{
				var match = DaysOfWeek.FirstOrDefault(d => string.Equals(d, day?.Trim(), StringComparison.OrdinalIgnoreCase));
				if (match is null)
				{
					errors.Add($"AirDays: '{day}' is not a day of the week.");
				}
				else if (!days.Any(d => d?.GetValue<string>() == match))
				{
					days.Add(match);
				}
			}

			Set("AirDays", days);
		}

		foreach (var field in changes.ClearFields ?? [])
		{
			if (string.Equals(field, "Name", StringComparison.OrdinalIgnoreCase))
			{
				errors.Add("Name cannot be cleared.");
				continue;
			}

			if (string.Equals(field, "ProviderIds", StringComparison.OrdinalIgnoreCase))
			{
				Set("ProviderIds", new JsonObject());
				continue;
			}

			var canonical = ClearableFields.FirstOrDefault(f => string.Equals(f, field?.Trim(), StringComparison.OrdinalIgnoreCase));
			if (canonical is null)
			{
				errors.Add($"ClearFields: '{field}' is not an editable field.");
				continue;
			}

			if (updates.ContainsKey(canonical))
			{
				errors.Add($"'{canonical}' is both set and cleared.");
				continue;
			}

			Set(canonical, ListFields.Contains(canonical) ? new JsonArray() : null);
		}

		if (errors.Count > 0)
		{
			return ([], errors);
		}

		var changed = new List<JellyfinFieldChange>();
		foreach (var (field, value) in updates)
		{
			var old = item[field];
			if (JsonNode.DeepEquals(Normalize(old, field), Normalize(value, field)))
			{
				continue;
			}

			changed.Add(new JellyfinFieldChange(field, old?.DeepClone(), value?.DeepClone()));
			item[field] = value;
		}

		return (changed, []);

		void SetString(string field, string? value)
		{
			if (value is not null)
			{
				Set(field, string.IsNullOrWhiteSpace(value) ? null : value.Trim());
			}
		}

		void SetList(string field, List<string>? values)
		{
			if (values is not null)
			{
				var array = new JsonArray();
				foreach (var value in values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
				{
					array.Add(value);
				}

				Set(field, array);
			}
		}

		void SetDate(string field, string? value)
		{
			if (value is null)
			{
				return;
			}

			if (!DateOnly.TryParseExact(value.Trim(), ["yyyy-MM-dd", "yyyy-M-d"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
			{
				errors.Add($"{field} '{value}' must be a date in yyyy-MM-dd form.");
				return;
			}

			Set(field, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00.0000000Z");
		}

		void SetNonNegative(string field, int? value)
		{
			if (value is { } number)
			{
				if (number < 0)
				{
					errors.Add($"{field} cannot be negative.");
				}
				else
				{
					Set(field, number);
				}
			}
		}
	}

	/// <summary>The item's context and editable metadata, with people and studios trimmed to what can be edited.</summary>
	public static JsonObject ToView(JsonObject item)
	{
		var view = new JsonObject();
		foreach (var field in ViewFields)
		{
			if (!item.TryGetPropertyValue(field, out var value) || value is null)
			{
				continue;
			}

			view[field] = field switch
			{
				"People" => new JsonArray(((value as JsonArray) ?? []).OfType<JsonObject>()
					.Select(p => (JsonNode)new JsonObject { ["Name"] = p["Name"]?.DeepClone(), ["Role"] = p["Role"]?.DeepClone(), ["Type"] = p["Type"]?.DeepClone() })
					.ToArray()),
				"Studios" => new JsonArray(((value as JsonArray) ?? []).OfType<JsonObject>()
					.Select(s => s["Name"]?.DeepClone())
					.ToArray()),
				_ => value.DeepClone(),
			};
		}

		return view;
	}

	/// <summary>Compares lists and dates the way Jellyfin stores them, so a no-op edit is not reported as a change.</summary>
	private static JsonNode? Normalize(JsonNode? value, string field) => field switch
	{
		"PremiereDate" or "EndDate" when value is JsonValue v && v.TryGetValue<string>(out var text)
			&& DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
			=> parsed.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
		"Studios" when value is JsonArray studios => new JsonArray(studios.Select(s => (s as JsonObject)?["Name"]?.DeepClone()).ToArray()),
		"People" when value is JsonArray people => new JsonArray(people.OfType<JsonObject>()
			.Select(p => (JsonNode)new JsonObject { ["Name"] = p["Name"]?.DeepClone(), ["Role"] = p["Role"]?.DeepClone(), ["Type"] = p["Type"]?.DeepClone() })
			.ToArray()),
		_ when value is null && ListFields.Contains(field) => new JsonArray(),
		"CommunityRating" or "CriticRating" when value is JsonValue n && n.TryGetValue<double>(out var number) => Math.Round(number, 3),
		_ => value,
	};

	private static JsonArray BuildStudios(JsonArray? existing, List<string> names)
	{
		var result = new JsonArray();
		foreach (var name in names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
		{
			var match = existing?.OfType<JsonObject>().FirstOrDefault(s => string.Equals(s["Name"]?.GetValue<string>(), name, StringComparison.OrdinalIgnoreCase));
			result.Add(match is not null ? match.DeepClone() : new JsonObject { ["Name"] = name });
		}

		return result;
	}

	private static JsonArray BuildPeople(JsonArray? existing, List<JellyfinPersonEdit> people, List<string> errors)
	{
		var result = new JsonArray();
		foreach (var person in people)
		{
			if (string.IsNullOrWhiteSpace(person.Name))
			{
				errors.Add("People entries need a Name.");
				continue;
			}

			var name = person.Name.Trim();
			var type = string.IsNullOrWhiteSpace(person.Type) ? "Actor" : person.Type.Trim();
			var role = string.IsNullOrWhiteSpace(person.Role) ? null : person.Role.Trim();

			// Keep the existing person's id (and image) when the same person is listed again.
			var match = existing?.OfType<JsonObject>().FirstOrDefault(p =>
				string.Equals(p["Name"]?.GetValue<string>(), name, StringComparison.OrdinalIgnoreCase)
				&& string.Equals(p["Type"]?.GetValue<string>(), type, StringComparison.OrdinalIgnoreCase));
			var entry = match is not null ? (JsonObject)match.DeepClone() : [];
			entry["Name"] = name;
			entry["Role"] = role;
			entry["Type"] = type;
			result.Add(entry);
		}

		return result;
	}
}
