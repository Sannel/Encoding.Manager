using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Sannel.Encoding.Manager.Web.Features.Data;
using Sannel.Encoding.Manager.Web.Features.Runner.Authentication;
using Sannel.Encoding.Manager.Web.Features.RunnerKeys.Dto;
using Sannel.Encoding.Manager.Web.Features.Shared.Services;
using RunnerApiKey = Sannel.Encoding.Manager.Web.Features.Runner.Entities.RunnerApiKey;
using RunnerEntity = Sannel.Encoding.Manager.Web.Features.Runner.Entities.Runner;

namespace Sannel.Encoding.Manager.Web.Features.RunnerKeys.Services;

/// <inheritdoc />
public class RunnerKeyService : IRunnerKeyService
{
	/// <summary>Longest accepted runner name.</summary>
	public const int MaxNameLength = 100;

	private const int _prefixLength = 10;
	private static readonly TimeSpan _touchInterval = TimeSpan.FromMinutes(1);

	// Last time each key's LastUsedAt was written, so authentication does not write on every request.
	private static readonly ConcurrentDictionary<Guid, DateTimeOffset> _lastTouched = new();

	private readonly IDbContextFactory<AppDbContext> _dbFactory;

	public RunnerKeyService(IDbContextFactory<AppDbContext> dbFactory) => this._dbFactory = dbFactory;

	/// <inheritdoc />
	public async Task<IReadOnlyList<RunnerKeyInfo>> ListAsync(CancellationToken ct = default)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct);
		var runners = await ctx.Runners.AsNoTracking().ToListAsync(ct);
		var keys = await ctx.RunnerApiKeys.AsNoTracking().ToDictionaryAsync(k => k.RunnerId, ct);
		return runners
			.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
			.Select(r =>
			{
				keys.TryGetValue(r.Id, out var key);
				return new RunnerKeyInfo
				{
					RunnerId = r.Id,
					Name = r.Name,
					IsEnabled = r.IsEnabled,
					LastSeenAt = r.LastSeenAt,
					KeyPrefix = key?.KeyPrefix,
					KeyCreatedAt = key?.CreatedAt,
					KeyCreatedBy = key?.CreatedBy,
					KeyLastUsedAt = key?.LastUsedAt,
				};
			})
			.ToList();
	}

	/// <inheritdoc />
	public async Task<GeneratedRunnerKey> CreateRunnerAsync(string name, ClaimsPrincipal createdBy, CancellationToken ct = default)
	{
		var normalized = ValidateName(name);
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct);
		var existing = await ctx.Runners.AsNoTracking().Select(r => r.Name).ToListAsync(ct);
		if (existing.Any(n => string.Equals(n, normalized, StringComparison.OrdinalIgnoreCase)))
		{
			throw new InvalidOperationException($"A runner named \"{normalized}\" already exists.");
		}

		var runner = new RunnerEntity { Name = normalized, IsEnabled = true };
		ctx.Runners.Add(runner);
		var (rawKey, key) = NewKey(runner.Id, createdBy);
		ctx.RunnerApiKeys.Add(key);
		await ctx.SaveChangesAsync(ct);
		return new GeneratedRunnerKey { RunnerId = runner.Id, RunnerName = runner.Name, Key = rawKey, KeyPrefix = key.KeyPrefix };
	}

	/// <inheritdoc />
	public async Task<GeneratedRunnerKey> RotateAsync(Guid runnerId, ClaimsPrincipal createdBy, CancellationToken ct = default)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct);
		var runner = await ctx.Runners.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runnerId, ct)
			?? throw new KeyNotFoundException("The runner no longer exists.");

		await ctx.RunnerApiKeys.Where(k => k.RunnerId == runnerId).ExecuteDeleteAsync(ct);
		var (rawKey, key) = NewKey(runnerId, createdBy);
		ctx.RunnerApiKeys.Add(key);
		await ctx.SaveChangesAsync(ct);
		return new GeneratedRunnerKey { RunnerId = runner.Id, RunnerName = runner.Name, Key = rawKey, KeyPrefix = key.KeyPrefix };
	}

	/// <inheritdoc />
	public async Task<bool> RevokeAsync(Guid runnerId, CancellationToken ct = default)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct);
		return await ctx.RunnerApiKeys.Where(k => k.RunnerId == runnerId).ExecuteDeleteAsync(ct) > 0;
	}

	/// <inheritdoc />
	public async Task<AuthenticatedRunner?> FindByKeyAsync(string rawKey, CancellationToken ct = default)
	{
		if (!rawKey.StartsWith(RunnerKeyDefaults.KeyPrefix, StringComparison.Ordinal))
		{
			return null;
		}

		var hash = Hash(rawKey);
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct);
		var match = await ctx.RunnerApiKeys.AsNoTracking()
			.Where(k => k.KeyHash == hash)
			.Join(ctx.Runners.AsNoTracking(), k => k.RunnerId, r => r.Id, (k, r) => new { Key = k, r.Name })
			.FirstOrDefaultAsync(ct);
		if (match is null)
		{
			return null;
		}

		// The lookup already matched; compare in constant time anyway so timing never depends on the key.
		return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(match.Key.KeyHash), Convert.FromHexString(hash))
			? new AuthenticatedRunner(match.Key.RunnerId, match.Name, match.Key.Id)
			: null;
	}

	/// <inheritdoc />
	public async Task TouchLastUsedAsync(Guid keyId, CancellationToken ct = default)
	{
		var now = DateTimeOffset.UtcNow;
		if (_lastTouched.TryGetValue(keyId, out var last) && now - last < _touchInterval)
		{
			return;
		}

		_lastTouched[keyId] = now;
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct);
		var key = await ctx.RunnerApiKeys.FirstOrDefaultAsync(k => k.Id == keyId, ct);
		if (key is not null)
		{
			key.LastUsedAt = now;
			await ctx.SaveChangesAsync(ct);
		}
	}

	/// <summary>Lower-case hex SHA-256 of a raw key.</summary>
	internal static string Hash(string rawKey) =>
		Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(rawKey)));

	/// <summary>The displayable start of a key — safe to log.</summary>
	public static string SafePrefix(string key) => key.Length > _prefixLength ? key[.._prefixLength] : key;

	/// <summary>Trims and validates a runner name.</summary>
	internal static string ValidateName(string? name)
	{
		var trimmed = name?.Trim() ?? string.Empty;
		// Messages are shown to the user as-is, so no parameter name is attached.
		if (trimmed.Length == 0)
		{
			throw new ArgumentException("Enter a runner name.");
		}

		if (trimmed.Length > MaxNameLength)
		{
			throw new ArgumentException($"The runner name can be at most {MaxNameLength} characters.");
		}

		if (trimmed.Any(char.IsControl))
		{
			throw new ArgumentException("The runner name cannot contain control characters.");
		}

		return trimmed;
	}

	private static (string RawKey, RunnerApiKey Entity) NewKey(Guid runnerId, ClaimsPrincipal createdBy)
	{
		var rawKey = RunnerKeyDefaults.KeyPrefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
		var entity = new RunnerApiKey
		{
			RunnerId = runnerId,
			KeyHash = Hash(rawKey),
			KeyPrefix = SafePrefix(rawKey),
			CreatedAt = DateTimeOffset.UtcNow,
			CreatedBy = UserIdentity.GetDisplayName(createdBy),
		};
		return (rawKey, entity);
	}
}
