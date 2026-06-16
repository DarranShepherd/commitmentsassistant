namespace CommitmentsAssistant.Domain.Abstractions;

/// <summary>A model exposed by the OpenAI-compatible endpoint.</summary>
public sealed record LmStudioModel(string Id, string? OwnedBy);

/// <summary>Result of a connectivity/model test.</summary>
public sealed record ModelTestResult(
    bool Success,
    string ModelName,
    TimeSpan ResponseTime,
    bool ValidJsonReturned,
    string? Error);

public sealed record ChatMessage(string Role, string Content);

/// <summary>
/// Generic client for an OpenAI-compatible endpoint (LM Studio). The application
/// must tolerate the server not running; methods surface failures rather than throw
/// for ordinary connectivity problems.
/// </summary>
public interface ILmStudioClient
{
    /// <summary>GET /v1/models. Returns empty list if the server is unavailable.</summary>
    Task<IReadOnlyList<LmStudioModel>> GetModelsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// POST /v1/chat/completions. Returns the raw assistant content. When
    /// <paramref name="jsonSchema"/> is supplied it is used as a strict structured-output
    /// schema (`response_format: json_schema`); otherwise <paramref name="requireJson"/>
    /// requests best-effort JSON mode. <paramref name="maxTokens"/> overrides the default
    /// completion-token budget when supplied (the distiller needs a larger budget than the
    /// per-message classifier).
    /// </summary>
    Task<string> CompleteAsync(
        string model,
        IReadOnlyList<ChatMessage> messages,
        bool requireJson,
        string? jsonSchema,
        CancellationToken cancellationToken,
        int? maxTokens = null);

    /// <summary>Sends a small structured classification request and reports diagnostics.</summary>
    Task<ModelTestResult> TestModelAsync(string model, CancellationToken cancellationToken);
}
