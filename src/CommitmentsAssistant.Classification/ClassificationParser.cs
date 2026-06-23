using System.Text.Json;
using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Models;

namespace CommitmentsAssistant.Classification;

/// <summary>Parses and validates a model reply into a <see cref="ClassificationResult"/>.</summary>
public static class ClassificationParser
{
    public static ClassificationResult Parse(string? rawContent)
    {
        var json = JsonExtraction.ExtractJsonObject(rawContent);
        if (json is null)
            return ClassificationResult.Invalid("No JSON object found in model response");

        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(json);
            root = doc.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            return ClassificationResult.Invalid($"Malformed JSON: {ex.Message}");
        }

        if (root.ValueKind != JsonValueKind.Object)
            return ClassificationResult.Invalid("Top-level JSON is not an object");

        var classificationStr = GetString(root, "classification");
        if (!Enum.TryParse<ClassificationType>(classificationStr, ignoreCase: true, out var classification))
            return ClassificationResult.Invalid($"Unknown classification '{classificationStr}'");

        var destinationStr = GetString(root, "destination");
        if (string.Equals(destinationStr, "Backlog", StringComparison.OrdinalIgnoreCase))
            return ClassificationResult.Invalid("Model attempted to choose Backlog, which is not permitted");
        if (!Enum.TryParse<Destination>(destinationStr, ignoreCase: true, out var destination))
            return ClassificationResult.Invalid($"Unknown destination '{destinationStr}'");

        // Priority is non-critical: an unrecognised value defaults to P2 rather than failing
        // the whole classification. (Enum.TryParse would leave P1 on failure — avoid that.)
        var priority = Enum.TryParse<Priority>(GetString(root, "priority"), ignoreCase: true, out var pri)
            ? pri : Priority.P2;

        var confidence = GetDouble(root, "confidence");
        if (double.IsNaN(confidence) || confidence < 0 || confidence > 1)
            return ClassificationResult.Invalid($"Confidence out of range: {confidence}");

        DateOnly? due = null;
        var dueStr = GetString(root, "dueDate");
        if (!string.IsNullOrWhiteSpace(dueStr) && DateOnly.TryParse(dueStr, out var d))
            due = d;

        return new ClassificationResult
        {
            ActionRequired = GetBool(root, "actionRequired"),
            Owner = NullIfEmpty(GetString(root, "owner")),
            Classification = classification,
            Priority = priority,
            Title = Trim(GetString(root, "title"), 500),
            Description = Trim(GetString(root, "description"), 2000),
            Destination = destination,
            Urgent = GetBool(root, "urgent"),
            DueDate = due,
            WaitingOn = NullIfEmpty(GetString(root, "waitingOn")),
            Resolved = GetBool(root, "resolved"),
            Confidence = confidence,
            Evidence = Trim(GetString(root, "evidence"), 700),
            DecisionSummary = Trim(GetString(root, "decisionSummary"), 700),
            IsValid = true
        };
    }

    private static string GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString() ?? "" : "";

    private static bool GetBool(JsonElement root, string name) =>
        root.TryGetProperty(name, out var el) &&
        (el.ValueKind == JsonValueKind.True ||
         (el.ValueKind == JsonValueKind.String && bool.TryParse(el.GetString(), out var b) && b));

    private static double GetDouble(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var el)) return double.NaN;
        return el.ValueKind switch
        {
            JsonValueKind.Number => el.GetDouble(),
            JsonValueKind.String when double.TryParse(el.GetString(), out var v) => v,
            _ => double.NaN
        };
    }

    private static string? NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s;
    private static string Trim(string s, int max) => s.Length <= max ? s : s[..max];
}
