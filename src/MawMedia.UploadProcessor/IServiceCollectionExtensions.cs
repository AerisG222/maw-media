using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MawMedia.UploadProcessor;

static class IServiceCollectionExtensions
{
    public static IServiceCollection AddUploadProcessor(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<UploadProcessorConfig>(config.GetSection(UploadProcessorConfig.SECTION));

        services
            .AddSingleton(TimeProvider.System)
            .AddSingleton(sp => new ProcessingClient(
                // one for as long as it runs, so it has to notice by itself when an address changes
                new HttpClient(new AccessTokenHandler(sp.GetRequiredService<IOptions<UploadProcessorConfig>>(), sp.GetRequiredService<TimeProvider>())
                {
                    InnerHandler = new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }
                }),
                sp.GetRequiredService<IOptions<UploadProcessorConfig>>(),
                sp.GetRequiredService<ILogger<ProcessingClient>>()))
            .AddSingleton<SourceInspector>()
            .AddSingleton<TaskRunner>();

        return services;
    }
}
