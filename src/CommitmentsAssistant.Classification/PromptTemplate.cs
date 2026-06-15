using System.Reflection;

namespace CommitmentsAssistant.Classification;

/// <summary>Loads the versioned, embedded classifier prompt.</summary>
public static class PromptTemplate
{
    private const string ResourceName = "CommitmentsAssistant.Classification.Prompts.classifier.v1.md";

    private static readonly Lazy<string> Cached = new(Load);

    public static string SystemPrompt => Cached.Value;

    public static string Version
    {
        get
        {
            var firstLine = SystemPrompt.Split('\n').FirstOrDefault() ?? "";
            return firstLine.StartsWith("PROMPT_VERSION:")
                ? firstLine["PROMPT_VERSION:".Length..].Trim()
                : "unknown";
        }
    }

    private static string Load()
    {
        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded prompt '{ResourceName}' not found");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
