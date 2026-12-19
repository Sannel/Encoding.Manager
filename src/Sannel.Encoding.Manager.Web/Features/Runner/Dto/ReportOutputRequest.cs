namespace Sannel.Encoding.Manager.Web.Features.Runner.Dto;

/// <summary>Request body a runner sends after it finished encoding one output file.</summary>
public class ReportOutputRequest
{
	/// <summary>Index of the track in the job's tracks.</summary>
	public int TrackIndex { get; set; }

	/// <summary>Angle number (1-based); 1 for titles with a single angle.</summary>
	public int Angle { get; set; } = 1;

	/// <summary>Path of the file relative to the output root (<c>TrackDestinationRoot</c>).</summary>
	public string RelativePath { get; set; } = string.Empty;

	/// <summary>Length the file should have, in seconds; 0 when not known.</summary>
	public double ExpectedDurationSeconds { get; set; }
}
