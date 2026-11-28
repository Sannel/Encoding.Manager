using System.Text.Json.Nodes;
using Sannel.Encoding.Manager.Web.Features.Configuration;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Configuration;

/// <summary>
/// Uses the real config/appsettings.json and config/keys/ next to the test assembly (ConfigureCommand's paths), so
/// these tests share one collection and never run in parallel with each other.
/// </summary>
[Collection(nameof(DecryptCommandTests))]
public sealed class DecryptCommandTests : IDisposable
{
	private readonly TextWriter _originalOut = Console.Out;
	private readonly TextWriter _originalError = Console.Error;
	private readonly StringWriter _out = new();
	private readonly StringWriter _error = new();

	public DecryptCommandTests()
	{
		Console.SetOut(this._out);
		Console.SetError(this._error);
		var config = new JsonObject
		{
			["AzureAd"] = new JsonObject
			{
				["ClientId"] = "plain-client-id",
				["ClientSecret"] = ConfigProtector.Protect("s3cret value"),
			},
			["Tvdb"] = new JsonObject { ["ApiKey"] = ConfigProtector.Protect("tvdb-key") },
			["Filesystem"] = new JsonObject
			{
				["Roots"] = new JsonArray(new JsonObject { ["Label"] = "G", ["Path"] = "/mnt/g" }),
			},
		};
		Directory.CreateDirectory(ConfigureCommand.ConfigDirectory);
		File.WriteAllText(ConfigureCommand.ConfigFilePath, config.ToJsonString());
	}

	[Fact]
	public void PrintsOneDecryptedValue()
	{
		Assert.Equal(0, DecryptCommand.Run(["AzureAd:ClientSecret"]));
		Assert.Equal("s3cret value", this._out.ToString().Trim());
	}

	[Fact]
	public void KeysAreCaseInsensitiveAndPlainValuesPassThrough()
	{
		Assert.Equal(0, DecryptCommand.Run(["azuread:clientid"]));
		Assert.Equal("plain-client-id", this._out.ToString().Trim());
	}

	[Fact]
	public void ArrayIndexesWork()
	{
		Assert.Equal(0, DecryptCommand.Run(["Filesystem:Roots:0:Path"]));
		Assert.Equal("/mnt/g", this._out.ToString().Trim());
	}

	[Fact]
	public void SeveralKeysPrintKeyValueLines()
	{
		Assert.Equal(0, DecryptCommand.Run(["AzureAd:ClientSecret", "Tvdb:ApiKey"]));
		Assert.Equal(["AzureAd:ClientSecret = s3cret value", "Tvdb:ApiKey = tvdb-key"], Lines(this._out));
	}

	[Fact]
	public void AllPrintsOnlyEncryptedValues()
	{
		Assert.Equal(0, DecryptCommand.Run(["--all"]));
		Assert.Equal(["AzureAd:ClientSecret = s3cret value", "Tvdb:ApiKey = tvdb-key"], Lines(this._out));
	}

	[Fact]
	public void MissingKeyFails()
	{
		Assert.Equal(1, DecryptCommand.Run(["Omdb:ApiKey"]));
		Assert.Contains("not set", this._error.ToString());
	}

	[Fact]
	public void NoArgumentsPrintsUsageAndFails()
	{
		Assert.Equal(1, DecryptCommand.Run([]));
		Assert.Contains("Usage: decrypt", this._out.ToString());
	}

	private static string[] Lines(StringWriter writer) =>
		writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

	public void Dispose()
	{
		Console.SetOut(this._originalOut);
		Console.SetError(this._originalError);
		File.Delete(ConfigureCommand.ConfigFilePath);
	}
}
