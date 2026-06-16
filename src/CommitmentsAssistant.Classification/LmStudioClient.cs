using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Domain.Configuration;
using Microsoft.Extensions.Logging;

namespace CommitmentsAssistant.Classification;

/// <summary>
/// Generic OpenAI-compatible client for LM Studio. Tolerates the server not running:
/// connectivity failures surface as empty results / failed test outcomes rather than
/// throwing. Refuses non-loopback endpoints unless explicitly allowed in configuration.
/// </summary>
public sealed class LmStudioClient : ILmStudioClient
{
    private readonly IHttpClientFactory _httpFactory;
    private readonly IConfigurationStore _config;
    private readonly ILogger<LmStudioClient> _logger;

    public LmStudioClient(IHttpClientFactory httpFactory, IConfigurationStore config, ILogger<LmStudioClient> logger)
    {
        _httpFactory = httpFactory;
        _config = config;
        _logger = logger;
    }

    private LmStudioConfiguration Cfg => _config.Current.LmStudio;

    /// <summary>Validates the configured endpoint, returning the base URI or null + reason.</summary>
    private Uri? ResolveBaseUri(out string? error)
    {
        error = null;
        var raw = Cfg.BaseUrl?.TrimEnd('/');
        if (string.IsNullOrWhiteSpace(raw) || !Uri.TryCreate(raw, UriKind.Absolute, out var uri))
        {
            error = "LM Studio base URL is invalid";
            return null;
        }

        var isLoopback = uri.IsLoopback || uri.Host is "localhost" or "127.0.0.1" or "::1";
        if (!isLoopback && !Cfg.AllowNonLoopbackEndpoint)
        {
            error = "Refusing non-loopback LM Studio endpoint (enable the explicit opt-in to allow)";
            _logger.LogWarning("Blocked non-loopback LM Studio endpoint {Host}", uri.Host);
            return null;
        }
        return uri;
    }

    private HttpClient CreateClient()
    {
        var client = _httpFactory.CreateClient("lmstudio");
        client.Timeout = TimeSpan.FromSeconds(Math.Max(5, Cfg.TimeoutSeconds));
        return client;
    }

    public async Task<IReadOnlyList<LmStudioModel>> GetModelsAsync(CancellationToken cancellationToken)
    {
        var baseUri = ResolveBaseUri(out var error);
        if (baseUri is null)
        {
            _logger.LogInformation("GetModels skipped: {Error}", error);
            return Array.Empty<LmStudioModel>();
        }

        try
        {
            using var client = CreateClient();
            using var response = await client.GetAsync($"{baseUri}/models", cancellationToken);
            response.EnsureSuccessStatusCode();
            var payload = await response.Content.ReadFromJsonAsync<ModelsResponse>(cancellationToken: cancellationToken);
            return (payload?.Data ?? new())
                .Select(m => new LmStudioModel(m.Id, m.OwnedBy))
                .ToList();
        }
        catch (Exception ex)
        {
            _logger.LogInformation("LM Studio unavailable while listing models: {Message}", ex.Message);
            return Array.Empty<LmStudioModel>();
        }
    }

    public async Task<string> CompleteAsync(
        string model,
        IReadOnlyList<ChatMessage> messages,
        bool requireJson,
        string? jsonSchema,
        CancellationToken cancellationToken,
        int? maxTokens = null)
    {
        var baseUri = ResolveBaseUri(out var error);
        if (baseUri is null)
            throw new InvalidOperationException(error ?? "LM Studio endpoint unavailable");

        var request = new ChatRequest
        {
            Model = model,
            Temperature = 0.1,
            MaxTokens = maxTokens is > 0 ? maxTokens.Value : 900,
            Messages = messages.Select(m => new ChatRequestMessage { Role = m.Role, Content = m.Content }).ToList(),
            ResponseFormat = BuildResponseFormat(requireJson, jsonSchema)
        };

        using var client = CreateClient();
        var url = $"{baseUri}/chat/completions";

        var response = await client.PostAsJsonAsync(url, request, cancellationToken);

        // Some LM Studio runtimes/models reject the `response_format: json_object` parameter
        // with a 400. In that case retry once WITHOUT structured-output mode — the prompt
        // already instructs the model to return JSON, which most models honour.
        if (response.StatusCode == HttpStatusCode.BadRequest && request.ResponseFormat is not null)
        {
            var firstBody = await SafeReadAsync(response, cancellationToken);
            response.Dispose();
            _logger.LogInformation("LM Studio rejected JSON mode (400); retrying without response_format. {Detail}",
                Trim(firstBody, 300));

            request.ResponseFormat = null;
            response = await client.PostAsJsonAsync(url, request, cancellationToken);
        }

        if (!response.IsSuccessStatusCode)
        {
            var body = await SafeReadAsync(response, cancellationToken);
            var status = (int)response.StatusCode;
            response.Dispose();
            throw new HttpRequestException($"LM Studio returned HTTP {status}. {Trim(body, 400)}");
        }

        try
        {
            var payload = await response.Content.ReadFromJsonAsync<ChatResponse>(cancellationToken: cancellationToken);
            return payload?.Choices.FirstOrDefault()?.Message?.Content ?? string.Empty;
        }
        finally
        {
            response.Dispose();
        }
    }

    private static async Task<string> SafeReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try { return await response.Content.ReadAsStringAsync(ct); }
        catch { return string.Empty; }
    }

    private static string Trim(string s, int max) =>
        string.IsNullOrEmpty(s) ? string.Empty : (s.Length <= max ? s : s[..max] + "…");

    private static ResponseFormat? BuildResponseFormat(bool requireJson, string? jsonSchema)
    {
        if (!requireJson) return null;
        if (!string.IsNullOrWhiteSpace(jsonSchema))
        {
            using var doc = JsonDocument.Parse(jsonSchema);
            return new ResponseFormat
            {
                Type = "json_schema",
                JsonSchema = new JsonSchemaSpec
                {
                    Name = ClassificationSchema.Name,
                    Strict = true,
                    Schema = doc.RootElement.Clone()
                }
            };
        }
        // Best-effort JSON mode for servers that support it; falls back to text on a 400.
        return new ResponseFormat { Type = "json_object" };
    }

    public async Task<ModelTestResult> TestModelAsync(string model, CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var messages = new[]
            {
                new ChatMessage("system", "Reply ONLY with a compact json object like {\"ok\": true}. Output json only, no prose."),
                new ChatMessage("user", "Health check. Respond in json.")
            };
            var content = await CompleteAsync(model, messages, requireJson: true,
                jsonSchema: ClassificationSchema.HealthCheckJson, cancellationToken);
            sw.Stop();

            var validJson = TryParseJsonObject(content);
            return new ModelTestResult(
                Success: !string.IsNullOrWhiteSpace(content),
                ModelName: model,
                ResponseTime: sw.Elapsed,
                ValidJsonReturned: validJson,
                Error: null);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new ModelTestResult(false, model, sw.Elapsed, false, ex.Message);
        }
    }

    private static bool TryParseJsonObject(string content)
    {
        var json = JsonExtraction.ExtractJsonObject(content);
        if (json is null) return false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch { return false; }
    }
}
