using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;

namespace MawMedia.Jobs.LocationCorrection;

// one location correction pass, for MawMedia.Jobs to run - see LocationFixer
public static class IServiceCollectionExtensions
{
    public static IServiceCollection AddLocationFixer(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        services
            .Configure<LocationCorrectionConfig>(configuration.GetSection("LocationCorrection"))
            .AddScoped<ILocationFixer, LocationFixer>();

        return services;
    }
}
