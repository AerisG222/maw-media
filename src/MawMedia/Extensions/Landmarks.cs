using MawMedia.Services;
using MawMedia.Services.Abstractions;

namespace MawMedia.Extensions;

public static class LandmarkExtensions
{
    // the api's own wikipedia client, for the summaries readers open
    // (docs/landmarks.md, "Api").  it names itself as the landmark job does
    // (WikimediaUserAgent), with the same optional Landmarks:UserAgent.  no resilience
    // handler: a reader is waiting, a failure is answered 502 and not cached, and
    // the next click tries again
    public static IServiceCollection AddLandmarkSummaries(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        var userAgent = WikimediaUserAgent.Build(configuration["Landmarks:UserAgent"]);

        services
            .AddHttpClient<IWikipediaSummaryClient, WikipediaSummaryClient>(client =>
            {
                client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", userAgent);
                client.Timeout = TimeSpan.FromSeconds(10);
            });

        return services;
    }
}
