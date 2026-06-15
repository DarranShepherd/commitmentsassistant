using System.Text.Json.Serialization;

namespace CommitmentsAssistant.Classification;

// Minimal OpenAI-compatible request/response DTOs for LM Studio.

internal sealed class ModelsResponse
{
    [JsonPropertyName("data")] public List<ModelData> Data { get; set; } = new();
}

internal sealed class ModelData
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("owned_by")] public string? OwnedBy { get; set; }
}

internal sealed class ChatRequest
{
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("messages")] public List<ChatRequestMessage> Messages { get; set; } = new();
    [JsonPropertyName("temperature")] public double Temperature { get; set; } = 0.1;
    [JsonPropertyName("max_tokens")] public int MaxTokens { get; set; } = 800;

    [JsonPropertyName("response_format")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ResponseFormat? ResponseFormat { get; set; }
}

internal sealed class ResponseFormat
{
    [JsonPropertyName("type")] public string Type { get; set; } = "json_object";

    [JsonPropertyName("json_schema")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonSchemaSpec? JsonSchema { get; set; }
}

internal sealed class JsonSchemaSpec
{
    [JsonPropertyName("name")] public string Name { get; set; } = "result";
    [JsonPropertyName("strict")] public bool Strict { get; set; } = true;
    [JsonPropertyName("schema")] public System.Text.Json.JsonElement Schema { get; set; }
}

internal sealed class ChatRequestMessage
{
    [JsonPropertyName("role")] public string Role { get; set; } = "user";
    [JsonPropertyName("content")] public string Content { get; set; } = "";
}

internal sealed class ChatResponse
{
    [JsonPropertyName("choices")] public List<ChatChoice> Choices { get; set; } = new();
}

internal sealed class ChatChoice
{
    [JsonPropertyName("message")] public ChatResponseMessage? Message { get; set; }
}

internal sealed class ChatResponseMessage
{
    [JsonPropertyName("content")] public string? Content { get; set; }
}
