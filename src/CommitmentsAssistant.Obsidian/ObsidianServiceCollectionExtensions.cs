using CommitmentsAssistant.Domain.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace CommitmentsAssistant.Obsidian;

public static class ObsidianServiceCollectionExtensions
{
    public static IServiceCollection AddObsidian(this IServiceCollection services)
    {
        services.AddSingleton<IObsidianVaultReader, ObsidianVaultReader>();
        services.AddSingleton<IObsidianVaultWriter, ObsidianVaultWriter>();
        return services;
    }
}
