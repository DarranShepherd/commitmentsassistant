using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CommitmentsAssistant.Persistence;

public sealed class SyncCursorStore : ISyncCursorStore
{
    private readonly IDbContextFactory<AssistantDbContext> _factory;
    public SyncCursorStore(IDbContextFactory<AssistantDbContext> factory) => _factory = factory;

    public async Task<SyncCursorState> GetAsync(string sourceKey, CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken);
        var row = await db.SyncCursors.FindAsync(new object?[] { sourceKey }, cancellationToken);
        return new SyncCursorState(row?.DeltaLink, row?.Watermark);
    }

    public async Task SetDeltaLinkAsync(string sourceKey, string? deltaLink, CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken);
        var row = await db.SyncCursors.FindAsync(new object?[] { sourceKey }, cancellationToken);
        if (row is null)
        {
            db.SyncCursors.Add(new SyncCursor { SourceKey = sourceKey, DeltaLink = deltaLink, UpdatedAt = DateTimeOffset.Now });
        }
        else
        {
            row.DeltaLink = deltaLink;
            row.UpdatedAt = DateTimeOffset.Now;
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task SetWatermarkAsync(string sourceKey, DateTimeOffset watermark, CancellationToken cancellationToken)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken);
        var row = await db.SyncCursors.FindAsync(new object?[] { sourceKey }, cancellationToken);
        if (row is null)
        {
            db.SyncCursors.Add(new SyncCursor { SourceKey = sourceKey, Watermark = watermark, UpdatedAt = DateTimeOffset.Now });
        }
        else
        {
            row.Watermark = watermark;
            row.UpdatedAt = DateTimeOffset.Now;
        }
        await db.SaveChangesAsync(cancellationToken);
    }
}
