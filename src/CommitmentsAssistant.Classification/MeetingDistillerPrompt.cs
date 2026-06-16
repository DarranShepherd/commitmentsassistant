using System.Reflection;

namespace CommitmentsAssistant.Classification;

/// <summary>Loads the versioned, embedded Stage-1 meeting-distiller prompt.</summary>
public static class MeetingDistillerPrompt
{
    private const string ResourceName = "CommitmentsAssistant.Classification.Prompts.meeting-distiller.v1.md";

    private static readonly Lazy<string> Cached = new(Load);

    public static string SystemPrompt => Cached.Value;

    private static string Load()
    {
        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded prompt '{ResourceName}' not found");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
