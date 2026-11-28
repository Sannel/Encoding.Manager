namespace Sannel.Encoding.Manager.Web.Features.Logging.Dto;

public class LogIngestRequest
{
	/// <summary>Ignored by the server: the source is the authenticated runner's name.</summary>
	public string Source { get; set; } = string.Empty;
	public List<LogEntryDto> Entries { get; set; } = [];
}
