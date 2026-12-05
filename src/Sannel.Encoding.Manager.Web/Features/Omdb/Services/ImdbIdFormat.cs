using System.Text.RegularExpressions;

namespace Sannel.Encoding.Manager.Web.Features.Omdb.Services;

/// <summary>Normalizes and validates IMDb ids (<c>tt</c> followed by digits, e.g. <c>tt10999120</c>).</summary>
public static partial class ImdbIdFormat
{
	/// <summary>The message shown when an IMDb id is not in the expected format.</summary>
	public const string InvalidMessage = "imdbId must look like \"tt\" followed by digits (e.g. tt10999120).";

	/// <summary>
	/// Trims <paramref name="value"/>; blank becomes null. Returns false when a non-blank value is not a valid
	/// IMDb id (then <paramref name="normalized"/> is null).
	/// </summary>
	public static bool TryNormalize(string? value, out string? normalized)
	{
		normalized = null;
		if (string.IsNullOrWhiteSpace(value))
		{
			return true;
		}

		var trimmed = value.Trim();
		if (!ImdbIdRegex().IsMatch(trimmed))
		{
			return false;
		}

		normalized = trimmed;
		return true;
	}

	[GeneratedRegex(@"^tt\d+$", RegexOptions.CultureInvariant)]
	private static partial Regex ImdbIdRegex();
}
