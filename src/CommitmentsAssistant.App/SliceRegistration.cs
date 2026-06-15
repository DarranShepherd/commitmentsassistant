using CommitmentsAssistant.Classification;
using CommitmentsAssistant.Graph;
using CommitmentsAssistant.Notifications;
using CommitmentsAssistant.Obsidian;
using Microsoft.Extensions.DependencyInjection;

namespace CommitmentsAssistant.App;

/// <summary>
/// Registers the optional integration layers. Each AddX extension is implemented in its
/// own slice; the shell remains runnable regardless of which are present.
/// </summary>
internal static class SliceRegistration
{
    public static void RegisterOptionalServices(IServiceCollection services)
    {
        services.AddObsidian();        // Slice 2
        services.AddClassification();  // Slice 3
        services.AddGraphIntegration(); // Slice 4/5
        services.AddNotifications();   // Slice 7
    }
}
