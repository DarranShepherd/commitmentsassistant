namespace CommitmentsAssistant.Persistence;

/// <summary>
/// Resolves the per-user local data locations under
/// %LOCALAPPDATA%\CommitmentsAssistant\. All operational state lives here.
/// </summary>
public static class AppPaths
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CommitmentsAssistant");

    public static string ConfigFile => Path.Combine(Root, "config.json");
    public static string DatabaseFile => Path.Combine(Root, "assistant.db");
    public static string LogsDirectory => Path.Combine(Root, "logs");
    public static string TokenCacheDirectory => Path.Combine(Root, "tokencache");
    public static string BackupsDirectory => Path.Combine(Root, "backups");

    public static string DatabaseConnectionString =>
        $"Data Source={DatabaseFile}";

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(TokenCacheDirectory);
        Directory.CreateDirectory(BackupsDirectory);
    }
}
