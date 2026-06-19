using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CommitmentsAssistant.Worker;

public static class WorkerServiceCollectionExtensions
{
    public static IServiceCollection AddWorker(this IServiceCollection services)
    {
        // Optional integration services are resolved with GetService so the pipeline runs
        // (and the app stays runnable) whether or not each slice's services are registered.
        services.AddSingleton<IScanPipeline>(sp => new ProcessingPipeline(
            sp.GetRequiredService<IDbContextFactory<AssistantDbContext>>(),
            sp.GetRequiredService<IConfigurationStore>(),
            sp.GetRequiredService<IActivityLog>(),
            sp.GetRequiredService<ILogger<ProcessingPipeline>>(),
            sp.GetService<IGraphIngestionService>(),
            sp.GetService<ICommitmentClassifier>(),
            sp.GetService<IObsidianVaultReader>(),
            sp.GetService<IObsidianVaultWriter>(),
            sp.GetService<INotificationGate>(),
            sp.GetService<IMeetingReviewService>(),
            sp.GetService<IMeetingDistiller>(),
            sp.GetService<ICandidateSummariser>()));

        services.AddSingleton<INotificationGate>(sp => new NotificationGate(
            sp.GetRequiredService<IDbContextFactory<AssistantDbContext>>(),
            sp.GetRequiredService<IConfigurationStore>(),
            sp.GetRequiredService<IActivityLog>(),
            sp.GetRequiredService<ILogger<NotificationGate>>(),
            sp.GetService<INotifier>()));

        services.AddSingleton<ScanOrchestrator>();
        services.AddSingleton<IScanCoordinator>(sp => sp.GetRequiredService<ScanOrchestrator>());
        services.AddHostedService(sp => sp.GetRequiredService<ScanOrchestrator>());
        return services;
    }
}
