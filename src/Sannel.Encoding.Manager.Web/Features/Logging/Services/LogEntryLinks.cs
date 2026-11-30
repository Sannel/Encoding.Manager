namespace Sannel.Encoding.Manager.Web.Features.Logging.Services;

/// <summary>Works out which runner and encode job a log entry is about.</summary>
public static class LogEntryLinks
{
	/// <summary>
	/// How long after a job finished a runner entry is still counted as part of it (the runner logs the clean-up, e.g. a
	/// failed upload or a temp-file error, just after it reports the result).
	/// </summary>
	public static readonly TimeSpan AfterJobGrace = TimeSpan.FromMinutes(2);

	/// <summary>
	/// Reads the <c>{JobId}</c> and <c>{RunnerName}</c> placeholders of a structured log message, e.g.
	/// <c>LogError("Job {JobId} failed on runner {RunnerName}: …")</c>.
	/// </summary>
	public static (Guid? JobId, string? RunnerName) FromState<TState>(TState state)
	{
		if (state is not IReadOnlyList<KeyValuePair<string, object?>> values)
		{
			return (null, null);
		}

		Guid? jobId = null;
		string? runnerName = null;
		foreach (var (key, value) in values)
		{
			if (jobId is null && string.Equals(key, "JobId", StringComparison.OrdinalIgnoreCase))
			{
				jobId = value switch
				{
					Guid g => g,
					string s when Guid.TryParse(s, out var parsed) => parsed,
					_ => null,
				};
			}
			else if (runnerName is null && string.Equals(key, "RunnerName", StringComparison.OrdinalIgnoreCase)
				&& value is string name && !string.IsNullOrWhiteSpace(name))
			{
				runnerName = name;
			}
		}

		return (jobId, runnerName);
	}

	/// <summary>
	/// The job a runner was working on at <paramref name="timestamp"/>: the most recently started of its jobs that had
	/// started by then and had not finished more than <see cref="AfterJobGrace"/> earlier. Null when it was idle.
	/// </summary>
	public static Guid? JobAt(DateTimeOffset timestamp, IEnumerable<RunnerJobWindow> jobs) =>
		jobs
			.Where(j => j.StartedAt <= timestamp && (j.CompletedAt is not { } end || timestamp <= end + AfterJobGrace))
			.OrderByDescending(j => j.StartedAt)
			.Select(j => (Guid?)j.JobId)
			.FirstOrDefault();
}
