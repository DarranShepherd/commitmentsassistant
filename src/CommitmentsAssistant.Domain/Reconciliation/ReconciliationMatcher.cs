using CommitmentsAssistant.Domain.Models;

namespace CommitmentsAssistant.Domain.Reconciliation;

/// <summary>Input describing the candidate being reconciled.</summary>
public sealed record ReconciliationInput(
    string SourceMetadataId,
    Uri? SourceUrl,
    string? ConversationId,
    string Title);

public sealed record MatchResult(MatchMethod Method, ObsidianTask? Task, double Score)
{
    public bool IsMatch => Method != MatchMethod.None;
    public static MatchResult NoMatch { get; } = new(MatchMethod.None, null, 0d);
}

/// <summary>
/// Compares a candidate against existing Obsidian tasks following the documented
/// priority order. Prefers declaring an item already represented over creating a
/// duplicate. Semantic similarity and model adjudication are higher tiers handled by
/// application code; this covers the deterministic tiers (1–4).
/// </summary>
public sealed class ReconciliationMatcher
{
    public double TitleSimilarityThreshold { get; init; } = 0.6;

    public MatchResult Match(ReconciliationInput input, IReadOnlyList<ObsidianTask> tasks)
    {
        // 1. Exact stored source identifier.
        var byId = tasks.FirstOrDefault(t =>
            !string.IsNullOrEmpty(t.SourceMetadataId) &&
            string.Equals(t.SourceMetadataId, input.SourceMetadataId, StringComparison.OrdinalIgnoreCase));
        if (byId is not null)
            return new MatchResult(MatchMethod.SourceIdentifier, byId, 1d);

        // 2. Exact source URL (captured inside the task text/metadata).
        if (input.SourceUrl is not null)
        {
            var url = input.SourceUrl.ToString();
            var byUrl = tasks.FirstOrDefault(t =>
                t.Text.Contains(url, StringComparison.OrdinalIgnoreCase));
            if (byUrl is not null)
                return new MatchResult(MatchMethod.SourceUrl, byUrl, 1d);
        }

        // 3. Same conversation.
        if (!string.IsNullOrEmpty(input.ConversationId))
        {
            var byConv = tasks.FirstOrDefault(t =>
                string.Equals(t.ConversationMetadataId, input.ConversationId, StringComparison.OrdinalIgnoreCase));
            if (byConv is not null)
                return new MatchResult(MatchMethod.Conversation, byConv, 0.9d);
        }

        // 4. Normalised title similarity.
        ObsidianTask? best = null;
        var bestScore = 0d;
        foreach (var task in tasks)
        {
            var score = TitleSimilarity.Similarity(input.Title, task.Text);
            if (score > bestScore)
            {
                bestScore = score;
                best = task;
            }
        }

        if (best is not null && bestScore >= TitleSimilarityThreshold)
            return new MatchResult(MatchMethod.TitleSimilarity, best, bestScore);

        return MatchResult.NoMatch;
    }
}
