using CommitmentsAssistant.Domain.Models;

namespace CommitmentsAssistant.Domain.Abstractions;

/// <summary>
/// Classifies an assembled conversation context. The classifier returns a structured
/// result only — it must never modify Obsidian or raise notifications. Application
/// code decides what action to take.
/// </summary>
public interface ICommitmentClassifier
{
    Task<ClassificationResult> ClassifyAsync(
        ClassificationRequest request,
        CancellationToken cancellationToken);
}
