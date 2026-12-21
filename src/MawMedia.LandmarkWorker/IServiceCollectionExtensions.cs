using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace MawMedia.LandmarkWorker;

public static class IServiceCollectionExtensions
{
    public static IServiceCollection AddLandmarkWorker(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        services
            .Configure<LandmarkConfig>(configuration.GetSection("Landmarks"))
            // the same admin the location corrector runs as, unless set apart -
            // so turning this on needs no new secret in the deploy
            .PostConfigure<LandmarkConfig>(config =>
            {
                if (config.UserId == Guid.Empty &&
                    Guid.TryParse(configuration["LocationCorrection:UserId"], out var userId))
                {
                    config.UserId = userId;
                }
            })
            .AddScoped<ILandmarkUpdater, LandmarkUpdater>()
            .AddHostedService<LandmarkWorker>()
            // deliberately no resilience handler - see WikimediaClient
            .AddHttpClient<IWikimediaClient, WikimediaClient>((sp, client) =>
            {
                var config = sp.GetRequiredService<IOptions<LandmarkConfig>>().Value;
                var version = typeof(WikimediaClient).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

                client.DefaultRequestHeaders.TryAddWithoutValidation(
                    "User-Agent",
                    config.UserAgent.Replace("{version}", version, StringComparison.Ordinal)
                );
                client.Timeout = TimeSpan.FromSeconds(30);
            });

        return services;
    }
}
