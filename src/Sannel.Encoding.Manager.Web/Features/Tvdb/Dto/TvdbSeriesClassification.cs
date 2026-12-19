namespace Sannel.Encoding.Manager.Web.Features.Tvdb.Dto;

/// <summary>What TVDB says a series is: used to tell anime from other shows.</summary>
/// <param name="OriginalLanguage">ISO 639-2 code of the original language (e.g. "jpn").</param>
/// <param name="OriginalCountry">ISO 3166-1 alpha-3 code of the original country (e.g. "jpn").</param>
/// <param name="Genres">Genre names (e.g. "Anime", "Animation", "Comedy").</param>
public sealed record TvdbSeriesClassification(string? OriginalLanguage, string? OriginalCountry, IReadOnlyList<string> Genres);
