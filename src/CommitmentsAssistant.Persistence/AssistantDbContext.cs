using CommitmentsAssistant.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CommitmentsAssistant.Persistence;

public sealed class AssistantDbContext : DbContext
{
    public AssistantDbContext(DbContextOptions<AssistantDbContext> options) : base(options) { }

    public DbSet<SyncCursor> SyncCursors => Set<SyncCursor>();
    public DbSet<CommunicationRecord> Communications => Set<CommunicationRecord>();
    public DbSet<CandidateRecord> Candidates => Set<CandidateRecord>();
    public DbSet<ObsidianTaskRef> ObsidianTasks => Set<ObsidianTaskRef>();
    public DbSet<UserDecisionRecord> UserDecisions => Set<UserDecisionRecord>();
    public DbSet<NotificationRecord> Notifications => Set<NotificationRecord>();
    public DbSet<ProcessingEvent> ProcessingEvents => Set<ProcessingEvent>();
    public DbSet<KeyValueState> State => Set<KeyValueState>();

    // SQLite cannot translate DateTimeOffset comparisons; store as UTC ticks (long) so
    // range queries (retention, settling, watermarks) translate to integer comparisons.
    private static readonly ValueConverter<DateTimeOffset, long> OffsetToTicks =
        new(d => d.UtcDateTime.Ticks, l => new DateTimeOffset(l, TimeSpan.Zero));
    private static readonly ValueConverter<DateTimeOffset?, long?> NullableOffsetToTicks =
        new(d => d == null ? null : d.Value.UtcDateTime.Ticks,
            l => l == null ? null : new DateTimeOffset(l.Value, TimeSpan.Zero));

    protected override void OnModelCreating(ModelBuilder b)
    {
        foreach (var entity in b.Model.GetEntityTypes())
        {
            foreach (var prop in entity.GetProperties())
            {
                if (prop.ClrType == typeof(DateTimeOffset))
                    prop.SetValueConverter(OffsetToTicks);
                else if (prop.ClrType == typeof(DateTimeOffset?))
                    prop.SetValueConverter(NullableOffsetToTicks);
            }
        }

        b.Entity<CommunicationRecord>().HasIndex(x => x.ExternalId).IsUnique();
        b.Entity<CommunicationRecord>().HasIndex(x => x.ConversationId);
        b.Entity<CommunicationRecord>().HasIndex(x => x.ContentHash);
        b.Entity<CandidateRecord>().HasIndex(x => x.SourceMetadataId).IsUnique();
        b.Entity<CandidateRecord>().HasIndex(x => x.Status);
        b.Entity<ObsidianTaskRef>().HasIndex(x => x.SourceMetadataId);
        b.Entity<NotificationRecord>().HasIndex(x => new { x.CandidateId, x.CandidateVersion });
        b.Entity<ProcessingEvent>().HasIndex(x => x.Timestamp);

        base.OnModelCreating(b);
    }
}
