using System.Text.Json;
using System.Text.Json.Nodes;

namespace Sannel.Encoding.Manager.Web.Features.Configuration;

/// <summary>
/// Prints decrypted values from <c>config/appsettings.json</c> (the file the <c>configure</c> command writes), using the
/// key ring in <c>config/keys/</c>.
/// </summary>
/// <remarks>
/// <code>
/// decrypt AzureAd:ClientSecret     # one value
/// decrypt Tvdb:ApiKey Omdb:ApiKey  # several values, one "key = value" line each
/// decrypt --all                    # every encrypted value in the file
/// </code>
/// </remarks>
public static class DecryptCommand
{
	/// <summary>Runs the command and returns the process exit code (0 = success).</summary>
	/// <param name="args">The arguments after <c>decrypt</c>.</param>
	public static int Run(IReadOnlyList<string> args)
	{
		if (args.Count == 0 || args.Any(a => a is "-h" or "--help"))
		{
			PrintUsage();
			return args.Count == 0 ? 1 : 0;
		}

		if (!File.Exists(ConfigureCommand.ConfigFilePath))
		{
			return Fail($"No config file at {ConfigureCommand.ConfigFilePath}. Run 'configure' first.");
		}

		JsonObject root;
		try
		{
			root = JsonNode.Parse(File.ReadAllText(ConfigureCommand.ConfigFilePath)) as JsonObject
				?? throw new JsonException("The file does not contain a JSON object.");
		}
		catch (JsonException ex)
		{
			return Fail($"Could not parse {ConfigureCommand.ConfigFilePath}: {ex.Message}");
		}

		try
		{
			if (args.Any(a => a.Equals("--all", StringComparison.OrdinalIgnoreCase)))
			{
				return PrintAll(root);
			}

			return args.Count == 1 ? PrintOne(root, args[0]) : PrintMany(root, args);
		}
		catch (InvalidOperationException ex)
		{
			return Fail(ex.Message);
		}
	}

	/// <summary>Prints just the value, so it can be captured, e.g. <c>secret=$(... decrypt AzureAd:ClientSecret)</c>.</summary>
	private static int PrintOne(JsonObject root, string key)
	{
		if (Find(root, key) is not { } value)
		{
			return Fail($"'{key}' is not set in {ConfigureCommand.ConfigFilePath}.");
		}

		Console.WriteLine(ConfigProtector.Unprotect(value));
		return 0;
	}

	private static int PrintMany(JsonObject root, IReadOnlyList<string> keys)
	{
		var exitCode = 0;
		foreach (var key in keys)
		{
			if (Find(root, key) is { } value)
			{
				Console.WriteLine($"{key} = {ConfigProtector.Unprotect(value)}");
			}
			else
			{
				Console.Error.WriteLine($"{key}: not set");
				exitCode = 1;
			}
		}

		return exitCode;
	}

	private static int PrintAll(JsonObject root)
	{
		var found = false;
		foreach (var (key, value) in Flatten(root, prefix: null))
		{
			if (ConfigProtector.IsEncrypted(value))
			{
				Console.WriteLine($"{key} = {ConfigProtector.Unprotect(value)}");
				found = true;
			}
		}

		if (!found)
		{
			Console.Error.WriteLine($"No encrypted values in {ConfigureCommand.ConfigFilePath}.");
		}

		return 0;
	}

	/// <summary>Looks up a colon-separated key (case-insensitive, like IConfiguration; numeric parts index arrays).</summary>
	private static string? Find(JsonObject root, string key)
	{
		JsonNode? node = root;
		foreach (var part in key.Split(':'))
		{
			node = node switch
			{
				JsonObject obj => obj.FirstOrDefault(p => p.Key.Equals(part, StringComparison.OrdinalIgnoreCase)).Value,
				JsonArray array when int.TryParse(part, out var index) && index >= 0 && index < array.Count => array[index],
				_ => null,
			};

			if (node is null)
			{
				return null;
			}
		}

		return node is JsonValue ? node.ToString() : null;
	}

	private static IEnumerable<(string Key, string Value)> Flatten(JsonNode? node, string? prefix)
	{
		switch (node)
		{
			case JsonObject obj:
				foreach (var (name, child) in obj)
				{
					foreach (var item in Flatten(child, prefix is null ? name : $"{prefix}:{name}"))
					{
						yield return item;
					}
				}

				break;
			case JsonArray array:
				for (var i = 0; i < array.Count; i++)
				{
					foreach (var item in Flatten(array[i], $"{prefix}:{i}"))
					{
						yield return item;
					}
				}

				break;
			case JsonValue value when prefix is not null:
				yield return (prefix, value.ToString());
				break;
		}
	}

	private static void PrintUsage()
	{
		Console.WriteLine("Usage: decrypt <Section:Key> [<Section:Key> ...]");
		Console.WriteLine("       decrypt --all");
		Console.WriteLine();
		Console.WriteLine($"Prints decrypted values from {ConfigureCommand.ConfigFilePath}");
		Console.WriteLine("(unencrypted values are printed as they are). Example: decrypt AzureAd:ClientSecret");
	}

	private static int Fail(string message)
	{
		Console.Error.WriteLine(message);
		return 1;
	}
}
