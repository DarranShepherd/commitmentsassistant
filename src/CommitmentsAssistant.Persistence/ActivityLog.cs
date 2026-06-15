using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CommitmentsAssistant.Persistence;

public sealed class ActivityLog : IActivityLog
{
    private readonly IDbContextFactory<AssistantDbContext> _factory;

    public ActivityLog(IDbContextFactory<AssistantDbContext> factory) => _factory = factory;

    public async Task RecordAsync(string category, string message, bool isError = false,
        string? correlationId = null, CancellationToken cancellationToken = default)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken);
        db.ProcessingEvents.Add(new ProcessingEvent
        {
            Timestamp = DateTimeOffset.Now,
            Category = category,
            Message = Trim(message, 1024),
            IsError = isError,
            CorrelationId = correlationId
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ActivityEntry>> GetRecentAsync(int count, CancellationToken cancellationToken = default)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken);
        var rows = await db.ProcessingEvents
            .OrderByDescending(e => e.Timestamp)
            .Take(count)
            .ToListAsync(cancellationToken);
        return rows
            .Select(e => new ActivityEntry(e.Timestamp, e.Category, e.Message, e.IsError))
            .ToList();
    }

    private static string Trim(string s, int max) =>
        string.IsNullOrEmpty(s) || s.Length <= max ? s : s[..max];
}
