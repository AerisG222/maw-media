using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace MawMedia.ReverseGeocodeWorker;

// one reverse geocode pass, for MawMedia.Jobs to run - see ReverseGeocodeUpdater
public static class IServiceCollectionExtensions
{
    public static IServiceCollection AddReverseGeocodeUpdater(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        services
            .Configure<ReverseGeocodeConfig>(configuration.GetSection("ReverseGeocode"))
            // the same admin the location corrector runs as, unless set apart
            .PostConfigure<ReverseGeocodeConfig>(config =>
            {
                if (config.UserId == Guid.Empty &&
                    Guid.TryParse(configuration["LocationCorrection:UserId"], out var userId))
                {
                    config.UserId = userId;
                }
            })
            .AddScoped<IReverseGeocodeUpdater, ReverseGeocodeUpdater>()
            // deliberately no resilience handler - see GoogleGeocodeClient
            .AddHttpClient<IGoogleGeocodeClient, GoogleGeocodeClient>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(30);
            });

        return services;
    }
}
