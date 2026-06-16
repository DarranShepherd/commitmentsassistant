namespace CommitmentsAssistant.Classification;

/// <summary>
/// Structured-output schema for the Stage-1 meeting distiller. The model returns an object
/// wrapping an <c>items</c> array (OpenAI structured output requires an object at the root).
/// Every field is required and strings carry "" when unknown so strict mode is satisfied.
/// </summary>
public static class MeetingDistillSchema
{
    public const string Name = "meeting_action_items";

    public const string Json = """
    {
      "type": "object",
      "additionalProperties": false,
      "required": ["items"],
      "properties": {
        "items": {
          "type": "array",
          "items": {
            "type": "object",
            "additionalProperties": false,
            "required": ["statement","owner","counterparty","evidenceQuote","approxTimestamp"],
            "properties": {
              "statement": { "type": "string" },
              "owner": { "type": "string" },
              "counterparty": { "type": "string" },
              "evidenceQuote": { "type": "string" },
              "approxTimestamp": { "type": "string" }
            }
          }
        }
      }
    }
    """;
}
