using Sannel.Encoding.Manager.Web.Features.Logging.Entities;

namespace Sannel.Encoding.Manager.Web.Features.Logging.Dto;

/// <summary>One page of log entries, newest first.</summary>
public sealed record LogQueryResult(int TotalCount, IReadOnlyList<LogEntry> Entries);
