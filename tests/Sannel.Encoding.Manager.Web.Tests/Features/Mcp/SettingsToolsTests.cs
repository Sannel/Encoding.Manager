using Microsoft.Extensions.Options;
using ModelContextProtocol;
using NSubstitute;
using Sannel.Encoding.Manager.Web.Features.Filesystem.Dto;
using Sannel.Encoding.Manager.Web.Features.Filesystem.Options;
using Sannel.Encoding.Manager.Web.Features.Mcp.Tools;
using Sannel.Encoding.Manager.Web.Features.Settings.Entities;
using Sannel.Encoding.Manager.Web.Features.Settings.Services;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Mcp;

/// <summary>update_settings changes only what it is given and applies the Settings page's checks.</summary>
public class SettingsToolsTests
{
	private readonly ISettingsService _settings = Substitute.For<ISettingsService>();

	private SettingsTools CreateTools()
	{
		var filesystem = Options.Create(new FilesystemOptions
		{
			Roots = [new RootDirectory { Label = "G", Path = "/g" }, new RootDirectory { Label = "H", Path = "/h" }, new RootDirectory { Label = "Q", Path = "/q" }],
		});
		return new SettingsTools(this._settings, filesystem);
	}

	[Fact]
	public async Task OnlyTheGivenValuesChange()
	{
		var current = new AppSettings { TrackDestinationRoot = "Q", TracksFolder = "tracks", AudioLanguages = "eng" };
		this._settings.GetSettingsAsync(Arg.Any<CancellationToken>()).Returns(current);

		await this.CreateTools().UpdateSettingsAsync(libraryRoots: ["h", "G"], audioLanguages: ["eng", "JPN"], ct: TestContext.Current.CancellationToken);

		await this._settings.Received(1).SaveSettingsAsync(Arg.Is<AppSettings>(s =>
			s.TrackDestinationRoot == "Q"
			&& s.TracksFolder == "tracks"
			&& s.LibraryRoots == "G,H"
			&& s.AudioLanguages == "eng,jpn"), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task NothingIsSavedWhenAValueIsInvalid()
	{
		this._settings.GetSettingsAsync(Arg.Any<CancellationToken>()).Returns(new AppSettings());
		var ct = TestContext.Current.CancellationToken;

		await Assert.ThrowsAsync<McpException>(() => this.CreateTools().UpdateSettingsAsync(outputRoot: "Z", ct: ct));
		await Assert.ThrowsAsync<McpException>(() => this.CreateTools().UpdateSettingsAsync(audioDefault: "Mp3", ct: ct));
		await Assert.ThrowsAsync<McpException>(() => this.CreateTools().UpdateSettingsAsync(libraryRoots: ["H"], ct: ct));
		await Assert.ThrowsAsync<McpException>(() => this.CreateTools().UpdateSettingsAsync(outputRoot: "Q", libraryRoots: ["H"], showsFolder: "Movies", ct: ct));

		await this._settings.DidNotReceive().SaveSettingsAsync(Arg.Any<AppSettings>(), Arg.Any<CancellationToken>());
	}
}
