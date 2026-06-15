using CommitmentsAssistant.Domain.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace CommitmentsAssistant.Notifications;

public static class NotificationsServiceCollectionExtensions
{
    public static IServiceCollection AddNotifications(this IServiceCollection services)
    {
        services.AddSingleton<INotifier, WindowsToastNotifier>();
        return services;
    }
}
