using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Sannel.Encoding.Manager.Web.Features.DiscMenu.Entities;
using Sannel.Encoding.Manager.Web.Features.Interlace.Entities;
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Entities;
using Sannel.Encoding.Manager.Web.Features.Logging.Entities;
using Sannel.Encoding.Manager.Web.Features.Mcp.Entities;
using Sannel.Encoding.Manager.Web.Features.Queue.Entities;
using Sannel.Encoding.Manager.Web.Features.Scan.Entities;
using Sannel.Encoding.Manager.Web.Features.Settings.Entities;
using Sannel.Encoding.Manager.Web.Features.Tvdb.Entities;
using Sannel.Encoding.Manager.Web.Features.Verification.Entities;
using RunnerEntity = Sannel.Encoding.Manager.Web.Features.Runner.Entities.Runner;
using RunnerApiKey = Sannel.Encoding.Manager.Web.Features.Runner.Entities.RunnerApiKey;

namespace Sannel.Encoding.Manager.Web.Features.Data;

public class AppDbContext : DbContext
{
	public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
	{
	}

	// SQLite has no native DateTimeOffset type; store as ISO-8601 text globally.
	protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
	{
		configurationBuilder
			.Properties<DateTimeOffset>()
			.HaveConversion<DateTimeOffsetToStringConverter>();

		configurationBuilder
			.Properties<DateTimeOffset?>()
			.HaveConversion<DateTimeOffsetToStringConverter>();
	}

	public DbSet<EncodeQueueItem> EncodeQueueItems => this.Set<EncodeQueueItem>();
	public DbSet<EncodingPreset> EncodingPresets => this.Set<EncodingPreset>();
	public DbSet<AppSettings> AppSettings => this.Set<AppSettings>();
	public DbSet<DiscScanCache> DiscScanCache => this.Set<DiscScanCache>();
	public DbSet<TvdbSeriesCache> TvdbSeriesCache => this.Set<TvdbSeriesCache>();
	public DbSet<TvdbEpisodeCache> TvdbEpisodeCache => this.Set<TvdbEpisodeCache>();
	public DbSet<RunnerEntity> Runners => this.Set<RunnerEntity>();
	public DbSet<RunnerApiKey> RunnerApiKeys => this.Set<RunnerApiKey>();
	public DbSet<JellyfinServer> JellyfinServers => this.Set<JellyfinServer>();
	public DbSet<JellyfinSyncProfile> JellyfinSyncProfiles => this.Set<JellyfinSyncProfile>();
	public DbSet<JellyfinDestinationRoot> JellyfinDestinationRoots => this.Set<JellyfinDestinationRoot>();
	public DbSet<JellyfinMetadataServerPair> JellyfinMetadataServerPairs => this.Set<JellyfinMetadataServerPair>();
	public DbSet<JellyfinMetadataChange> JellyfinMetadataChanges => this.Set<JellyfinMetadataChange>();
	public DbSet<LogEntry> LogEntries => this.Set<LogEntry>();
	public DbSet<UserApiKey> UserApiKeys => this.Set<UserApiKey>();
	public DbSet<DiscMenuCache> DiscMenuCache => this.Set<DiscMenuCache>();
	public DbSet<InterlaceProbeCache> InterlaceProbeCache => this.Set<InterlaceProbeCache>();
	public DbSet<EncodeOutputFile> EncodeOutputFiles => this.Set<EncodeOutputFile>();

	protected override void OnModelCreating(ModelBuilder modelBuilder)
	{
		base.OnModelCreating(modelBuilder);

		modelBuilder.Entity<EncodeQueueItem>(entity =>
		{
			entity.HasKey(e => e.Id);
		});

		modelBuilder.Entity<EncodingPreset>(entity =>
		{
			entity.HasKey(e => e.Id);
		});

		modelBuilder.Entity<DiscScanCache>(entity =>
		{
			entity.HasKey(e => e.InputPath);
		});

		modelBuilder.Entity<TvdbSeriesCache>(entity =>
		{
			entity.HasKey(e => e.SeriesId);
		});

		modelBuilder.Entity<TvdbEpisodeCache>(entity =>
		{
			entity.HasKey(e => new { e.SeriesId, e.OrderType, e.SeasonNumber, e.EpisodeNumber });
		});

		modelBuilder.Entity<RunnerEntity>(entity =>
		{
			entity.HasKey(e => e.Id);
			entity.HasIndex(e => e.Name).IsUnique();
		});

		modelBuilder.Entity<RunnerApiKey>(entity =>
		{
			entity.HasKey(e => e.Id);
			entity.HasIndex(e => e.RunnerId).IsUnique();
			entity.HasIndex(e => e.KeyHash).IsUnique();
			entity.Property(e => e.KeyHash).HasMaxLength(64);
			entity.Property(e => e.KeyPrefix).HasMaxLength(16);
			entity.Property(e => e.CreatedBy).HasMaxLength(256);
			entity.HasOne<RunnerEntity>()
				.WithOne()
				.HasForeignKey<RunnerApiKey>(e => e.RunnerId)
				.OnDelete(DeleteBehavior.Cascade);
		});

		modelBuilder.Entity<JellyfinServer>(entity =>
		{
			entity.HasKey(e => e.Id);
		});

		modelBuilder.Entity<JellyfinSyncProfile>(entity =>
		{
			entity.HasKey(e => e.Id);
			entity.HasOne(e => e.ServerA)
				.WithMany()
				.HasForeignKey(e => e.ServerAId)
				.OnDelete(DeleteBehavior.Restrict);
			entity.HasOne(e => e.ServerB)
				.WithMany()
				.HasForeignKey(e => e.ServerBId)
				.OnDelete(DeleteBehavior.Restrict);
		});

		modelBuilder.Entity<JellyfinDestinationRoot>(entity =>
		{
			entity.HasKey(e => e.Id);
			entity.HasOne(e => e.Server)
				.WithMany()
				.HasForeignKey(e => e.ServerId)
				.OnDelete(DeleteBehavior.Cascade);
		});

		modelBuilder.Entity<JellyfinMetadataServerPair>(entity =>
		{
			entity.HasKey(e => e.Id);
			entity.HasOne(e => e.SourceServer)
				.WithMany()
				.HasForeignKey(e => e.SourceServerId)
				.OnDelete(DeleteBehavior.Restrict);
			entity.HasOne(e => e.DestinationServer)
				.WithMany()
				.HasForeignKey(e => e.DestinationServerId)
				.OnDelete(DeleteBehavior.Restrict);
		});

		modelBuilder.Entity<JellyfinMetadataChange>(entity =>
		{
			entity.HasKey(e => e.Id);
			entity.HasIndex(e => e.CreatedAt);
			entity.HasIndex(e => new { e.ServerId, e.ItemId });
			entity.Property(e => e.ServerName).HasMaxLength(256);
			entity.Property(e => e.ItemId).HasMaxLength(64);
			entity.Property(e => e.ItemName).HasMaxLength(512);
			entity.Property(e => e.ItemType).HasMaxLength(64);
			entity.Property(e => e.Action).HasMaxLength(32);
			entity.Property(e => e.ChangedBy).HasMaxLength(256);
			entity.Property(e => e.ChangedByObjectId).HasMaxLength(128);
			entity.Property(e => e.Via).HasMaxLength(16);
		});

		modelBuilder.Entity<LogEntry>(entity =>
		{
			entity.HasKey(e => e.Id);
			entity.HasIndex(e => e.Timestamp);
			entity.HasIndex(e => e.Level);
			entity.HasIndex(e => e.Source);
			entity.HasIndex(e => e.JobId);
			entity.Property(e => e.RunnerName).HasMaxLength(200);
		});

		modelBuilder.Entity<UserApiKey>(entity =>
		{
			entity.HasKey(e => e.Id);
			entity.HasIndex(e => e.UserObjectId).IsUnique();
			entity.HasIndex(e => e.KeyHash).IsUnique();
			entity.Property(e => e.UserObjectId).HasMaxLength(128);
			entity.Property(e => e.KeyHash).HasMaxLength(64);
			entity.Property(e => e.KeyPrefix).HasMaxLength(16);
		});

		modelBuilder.Entity<DiscMenuCache>(entity =>
		{
			entity.HasKey(e => e.InputPath);
		});

		modelBuilder.Entity<InterlaceProbeCache>(entity =>
		{
			entity.HasKey(e => e.Id);
			entity.HasIndex(e => new { e.SourcePath, e.Playlist }).IsUnique();
			entity.Property(e => e.SourcePath).HasMaxLength(1024);
			entity.Property(e => e.Verdict).HasMaxLength(16);
			entity.Property(e => e.FfmpegVersion).HasMaxLength(128);
		});

		modelBuilder.Entity<EncodeOutputFile>(entity =>
		{
			entity.HasKey(e => e.Id);
			entity.HasIndex(e => new { e.QueueItemId, e.TrackIndex, e.Angle }).IsUnique();
			entity.HasIndex(e => e.Status);
			entity.Property(e => e.RelativePath).HasMaxLength(1024);
			entity.Property(e => e.DestinationRootLabel).HasMaxLength(256);
			entity.Property(e => e.DestinationRelativePath).HasMaxLength(1024);
			entity.Property(e => e.Status).HasMaxLength(16);
			entity.HasOne<EncodeQueueItem>()
				.WithMany()
				.HasForeignKey(e => e.QueueItemId)
				.OnDelete(DeleteBehavior.Cascade);
		});
	}
}
