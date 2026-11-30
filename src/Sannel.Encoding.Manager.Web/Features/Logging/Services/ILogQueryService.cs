using Sannel.Encoding.Manager.Web.Features.Logging.Dto;
using Sannel.Encoding.Manager.Web.Features.Logging.Entities;

namespace Sannel.Encoding.Manager.Web.Features.Logging.Services;

/// <summary>Reads the stored application logs (server and runner entries, Warning and above).</summary>
public interface ILogQueryService
{
	/// <summary>Entries matching <paramref name="query"/>, newest first.</summary>
	Task<LogQueryResult> QueryAsync(LogQuery query, CancellationToken ct = default);

	/// <summary>One entry by id, or null.</summary>
	Task<LogEntry?> GetAsync(long id, CancellationToken ct = default);
}
