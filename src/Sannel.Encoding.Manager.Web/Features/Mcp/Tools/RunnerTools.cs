using System.ComponentModel;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Sannel.Encoding.Manager.Web.Features.Runners.Services;

namespace Sannel.Encoding.Manager.Web.Features.Mcp.Tools;

/// <summary>MCP tools for the Runners page: list runners, enable or disable, reset and delete them. Runner keys are not exposed.</summary>
[McpServerToolType]
public class RunnerTools
{
	private const string RunnerDescription = "Runner name or id (from list_runners).";

	private readonly IRunnerManagementService _runners;

	public RunnerTools(IRunnerManagementService runners) =>
		this._runners = runners;

	[McpServerTool(Name = "list_runners", ReadOnly = true, Idempotent = true)]
	[Description("Lists the encoding runners: id, name, whether it is enabled, when it last checked in and the job it is working on. No keys.")]
	public async Task<JsonArray> ListRunnersAsync(CancellationToken ct) =>
		new((await this._runners.GetRunnersAsync(ct)).Select(r => (JsonNode)new JsonObject
		{
			["Id"] = r.Id.ToString(),
			["Name"] = r.Name,
			["IsEnabled"] = r.IsEnabled,
			["LastSeenAt"] = r.LastSeenAt,
			["CurrentJobId"] = r.CurrentJobId?.ToString(),
			["CurrentJobName"] = r.CurrentJobName,
			["CurrentJobStatus"] = r.CurrentJobStatus,
		}).ToArray());

	[McpServerTool(Name = "set_runner_enabled", Destructive = false, Idempotent = true)]
	[Description("Enables or disables a runner, like the Runners page switch. A disabled runner takes no new jobs; a job it is encoding keeps running.")]
	public async Task<JsonObject> SetRunnerEnabledAsync(
		[Description(RunnerDescription)] string runner,
		[Description("true to let it take jobs, false to stop it taking new ones.")] bool enabled,
		CancellationToken ct)
	{
		var id = await this.ResolveAsync(runner, ct);
		await this._runners.SetEnabledAsync(id, enabled, ct);
		return new JsonObject { ["Id"] = id.ToString(), ["IsEnabled"] = enabled };
	}

	[McpServerTool(Name = "reset_runner", Destructive = true)]
	[Description("Resets a runner, like the Runners page: it is disabled and the job it is encoding is asked to cancel. Confirm with the user first.")]
	public async Task<JsonObject> ResetRunnerAsync(
		[Description(RunnerDescription)] string runner,
		CancellationToken ct)
	{
		var id = await this.ResolveAsync(runner, ct);
		if (!await this._runners.ResetRunnerAsync(id, ct))
		{
			throw new McpException($"Runner {runner} was not found.");
		}

		return new JsonObject { ["Id"] = id.ToString(), ["Status"] = "Reset" };
	}

	[McpServerTool(Name = "delete_runner", Destructive = true)]
	[Description("Removes a runner from the Runners page list. Its runner key is not revoked (that is done on the Runner Keys page). Confirm with the user first.")]
	public async Task<JsonObject> DeleteRunnerAsync(
		[Description(RunnerDescription)] string runner,
		CancellationToken ct)
	{
		var id = await this.ResolveAsync(runner, ct);
		await this._runners.DeleteRunnerAsync(id, ct);
		return new JsonObject { ["Id"] = id.ToString(), ["Status"] = "Deleted" };
	}

	private async Task<Guid> ResolveAsync(string runner, CancellationToken ct)
	{
		var all = await this._runners.GetRunnersAsync(ct);
		var match = Guid.TryParse(runner, out var id)
			? all.FirstOrDefault(r => r.Id == id)
			: all.FirstOrDefault(r => string.Equals(r.Name, runner?.Trim(), StringComparison.OrdinalIgnoreCase));
		return match?.Id ?? throw new McpException(all.Count == 0
			? "No runners are registered."
			: $"No runner '{runner}'. Runners: {string.Join(", ", all.Select(r => r.Name))}.");
	}
}
