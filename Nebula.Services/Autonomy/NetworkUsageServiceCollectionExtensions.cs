using Microsoft.Extensions.DependencyInjection;

namespace Nebula.Services.Autonomy;

public static class NetworkUsageServiceCollectionExtensions
{
    public static IServiceCollection AddNebulaNetworkUsageTracking(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.ConfigureHttpClientDefaults(builder =>
            builder.AddHttpMessageHandler(() => new NetworkUsageHandler()));
        return services;
    }
}
