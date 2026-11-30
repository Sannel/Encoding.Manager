using Microsoft.Extensions.Logging;
using Sannel.Encoding.Manager.Web.Features.Logging.Services;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Logging;

public class LogEntryLinksTests
{
	[Fact]
	public void ReadsJobAndRunnerFromAStructuredMessage()
	{
		var jobId = Guid.NewGuid();
		var logger = new CapturingLogger();

		logger.LogError("Job {JobId} failed on runner {RunnerName}: {Error}", jobId, "arcade-1", "boom");

		var (job, runner) = logger.Links!.Value;
		Assert.Equal(jobId, job);
		Assert.Equal("arcade-1", runner);
	}

	[Fact]
	public void AcceptsAJobIdWrittenAsText()
	{
		var jobId = Guid.NewGuid();
		var logger = new CapturingLogger();

		logger.LogWarning("Retrying job {JobId}", jobId.ToString());

		Assert.Equal(jobId, logger.Links!.Value.JobId);
		Assert.Null(logger.Links!.Value.RunnerName);
	}

	[Fact]
	public void PlainMessagesHaveNoLinks()
	{
		var logger = new CapturingLogger();

		logger.LogWarning("Disk almost full");

		Assert.Equal((null, null), logger.Links!.Value);
	}

	[Fact]
	public void JobAtPicksTheJobTheRunnerWasWorkingOn()
	{
		var t0 = new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
		var first = new RunnerJobWindow(Guid.NewGuid(), t0, t0.AddMinutes(30));
		var second = new RunnerJobWindow(Guid.NewGuid(), t0.AddMinutes(31), null);
		RunnerJobWindow[] jobs = [first, second];

		Assert.Null(LogEntryLinks.JobAt(t0.AddMinutes(-1), jobs));
		Assert.Equal(first.JobId, LogEntryLinks.JobAt(t0.AddMinutes(10), jobs));
		// Just after the first job ended (clean-up logging), before the next one started.
		Assert.Equal(first.JobId, LogEntryLinks.JobAt(t0.AddMinutes(30).AddSeconds(30), jobs));
		// Once the next job started, entries belong to it even inside the first job's grace period.
		Assert.Equal(second.JobId, LogEntryLinks.JobAt(t0.AddMinutes(31).AddSeconds(10), jobs));
		Assert.Equal(second.JobId, LogEntryLinks.JobAt(t0.AddHours(5), jobs));
	}

	[Fact]
	public void JobAtIsNullWhenTheRunnerWasIdle()
	{
		var t0 = new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
		RunnerJobWindow[] jobs = [new(Guid.NewGuid(), t0, t0.AddMinutes(30))];

		Assert.Null(LogEntryLinks.JobAt(t0.AddMinutes(30) + LogEntryLinks.AfterJobGrace + TimeSpan.FromSeconds(1), jobs));
	}

	private sealed class CapturingLogger : ILogger
	{
		public (Guid? JobId, string? RunnerName)? Links { get; private set; }

		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

		public bool IsEnabled(LogLevel logLevel) => true;

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
			this.Links = LogEntryLinks.FromState(state);
	}
}
