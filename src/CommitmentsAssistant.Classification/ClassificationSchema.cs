namespace CommitmentsAssistant.Classification;

/// <summary>
/// JSON Schema for structured-output (`response_format: json_schema`) classification.
/// Constrains the model to emit exactly the fields the parser expects.
/// </summary>
public static class ClassificationSchema
{
    public const string Name = "commitment_classification";

    public const string Json = """
    {
      "type": "object",
      "additionalProperties": false,
      "required": ["actionRequired","owner","classification","priority","title","description","destination","urgent","dueDate","waitingOn","resolved","confidence","evidence","decisionSummary"],
      "properties": {
        "actionRequired": { "type": "boolean" },
        "owner": { "type": "string" },
        "classification": { "type": "string", "enum": ["ExplicitRequest","ExplicitCommitment","PossibleAction","MissedReply","WaitingOnOther","Resolved","Informational"] },
        "priority": { "type": "string", "enum": ["P1","P2","P3"] },
        "title": { "type": "string" },
        "description": { "type": "string" },
        "destination": { "type": "string", "enum": ["Daily","Now","Soon","Inbox","None"] },
        "urgent": { "type": "boolean" },
        "dueDate": { "type": "string" },
        "waitingOn": { "type": "string" },
        "resolved": { "type": "boolean" },
        "confidence": { "type": "number" },
        "evidence": { "type": "string" },
        "decisionSummary": { "type": "string" }
      }
    }
    """;

    /// <summary>Tiny schema used by the "Test model" health check.</summary>
    public const string HealthCheckJson = """
    { "type": "object", "additionalProperties": false, "required": ["ok"], "properties": { "ok": { "type": "boolean" } } }
    """;
}
