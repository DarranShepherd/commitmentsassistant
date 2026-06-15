using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Domain.Models;
using Microsoft.Extensions.Logging;

namespace CommitmentsAssistant.Classification;

/// <summary>
/// <see cref="ICommitmentClassifier"/> backed by LM Studio. Requires strict JSON output,
/// validates it, and retries exactly once with a repair instruction on malformed output.
/// Returns a structured result only — it never writes to Obsidian or raises notifications.
/// </summary>
public sealed class LmStudioClassifier : ICommitmentClassifier
{
    private readonly ILmStudioClient _client;
    private readonly IConfigurationStore _config;
    private readonly ILogger<LmStudioClassifier> _logger;

    public LmStudioClassifier(ILmStudioClient client, IConfigurationStore config, ILogger<LmStudioClassifier> logger)
    {
        _client = client;
        _config = config;
        _logger = logger;
    }

    public async Task<ClassificationResult> ClassifyAsync(ClassificationRequest request, CancellationToken cancellationToken)
    {
        var model = _config.Current.LmStudio.SelectedModel;
        if (string.IsNullOrWhiteSpace(model))
            return ClassificationResult.Invalid("No LM Studio model selected");

        var userMessage = ContextFormatter.Format(request);
        var messages = new List<ChatMessage>
        {
            new("system", PromptTemplate.SystemPrompt),
            new("user", userMessage)
        };

        string raw;
        try
        {
            raw = await _client.CompleteAsync(model, messages, requireJson: true,
                jsonSchema: ClassificationSchema.Json, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Classification call failed: {Message}", ex.Message);
            return ClassificationResult.Invalid($"LM Studio call failed: {ex.Message}");
        }

        var result = ClassificationParser.Parse(raw);
        if (result.IsValid)
            return result;

        // One repair attempt.
        _logger.LogInformation("Model output invalid ({Error}); retrying with repair instruction", result.ValidationError);
        messages.Add(new ChatMessage("assistant", Truncate(raw, 1500)));
        messages.Add(new ChatMessage("user",
            "Your previous reply was not valid JSON for the required schema. " +
            "Reply again with ONLY a single minified JSON object containing exactly the required fields, and nothing else."));

        try
        {
            var retry = await _client.CompleteAsync(model, messages, requireJson: true,
                jsonSchema: ClassificationSchema.Json, cancellationToken);
            var retried = ClassificationParser.Parse(retry);
            if (!retried.IsValid)
                _logger.LogWarning("Repair attempt still invalid: {Error}", retried.ValidationError);
            return retried;
        }
        catch (Exception ex)
        {
            return ClassificationResult.Invalid($"Repair attempt failed: {ex.Message}");
        }
    }

    private static string Truncate(string s, int max) => string.IsNullOrEmpty(s) || s.Length <= max ? s : s[..max];
}
