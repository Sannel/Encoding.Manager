namespace Sannel.Encoding.Manager.Web.Features.DiscWork.Dto;

/// <summary>A kind of work that reads a disc (or media file) and runs through the disc work queue.</summary>
public enum DiscWorkKind
{
	/// <summary>HandBrakeCLI title scan.</summary>
	Scan,

	/// <summary>Disc menu inspection (DiscMenu.Probe: menu map + screenshots).</summary>
	MenuInspection,

	/// <summary>ffmpeg idet interlace probe of a Blu-ray title or media file.</summary>
	InterlaceProbe,
}
