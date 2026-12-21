using MawMedia.LandmarkWorker;
using MawMedia.Services;
using MawMedia.Services.Abstractions;

namespace MawMedia.Extensions;

public static class LandmarkExtensions
{
    // the api's own wikipedia client, for the summaries readers open
    // (docs/landmarks.md, "Api").  it reads the worker's config section only for
    // the user agent, so both identify themselves the same way.  no resilience
    // handler: a reader is waiting, a failure is answered 502 and not cached, and
    // the next click tries again
    public static IServiceCollection AddLandmarkSummaries(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        var config = configuration.GetSection("Landmarks").Get<LandmarkConfig>() ?? new LandmarkConfig();

        services
            .AddHttpClient<IWikipediaSummaryClient, WikipediaSummaryClient>(client =>
            {
                client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", config.BuildUserAgent());
                client.Timeout = TimeSpan.FromSeconds(10);
            });

        return services;
    }
}
