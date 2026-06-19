using CommitmentsAssistant.Domain.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace CommitmentsAssistant.Classification;

public static class ClassificationServiceCollectionExtensions
{
    public static IServiceCollection AddClassification(this IServiceCollection services)
    {
        services.AddHttpClient("lmstudio");
        services.AddSingleton<ILmStudioClient, LmStudioClient>();
        services.AddSingleton<ICommitmentClassifier, LmStudioClassifier>();
        services.AddSingleton<ICandidateSummariser, LmStudioCandidateSummariser>();
        services.AddSingleton<IMeetingDistiller, LmStudioMeetingDistiller>();
        return services;
    }
}
