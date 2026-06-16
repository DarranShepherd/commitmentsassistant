using CommitmentsAssistant.Domain.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CommitmentsAssistant.Graph;

public static class GraphServiceCollectionExtensions
{
    public static IServiceCollection AddGraphIntegration(this IServiceCollection services)
    {
        services.AddSingleton<IGraphAuthenticator>(sp =>
        {
            var cacheDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CommitmentsAssistant", "tokencache");
            return new GraphAuthenticator(
                sp.GetRequiredService<IConfigurationStore>(),
                sp.GetRequiredService<ILogger<GraphAuthenticator>>(),
                cacheDir);
        });

        services.AddSingleton<GraphClientProvider>();
        services.AddSingleton<OutlookIngestionService>();
        services.AddSingleton<TeamsIngestionService>();
        services.AddSingleton<IGraphIngestionService, GraphIngestionService>();
        services.AddSingleton<IMeetingReviewService, MeetingsIngestionService>();
        return services;
    }
}
