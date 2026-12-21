using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MawMedia.Services;

// the database, as the api and the jobs (MawMedia.Jobs) both reach it: one data
// source from Npgsql:ConnectionString, with nodatime types
public static class NpgsqlExtensions
{
    public static IServiceCollection AddNpgsql(
        this IServiceCollection services,
        IConfiguration config
    )
    {
        ArgumentNullException.ThrowIfNull(config);

        var connString = config["Npgsql:ConnectionString"];

        ArgumentException.ThrowIfNullOrWhiteSpace(connString);

        services
            .AddNpgsqlDataSource(
                connString,
                builder => builder
                    .UseNodaTime()
                    .Build()
            );

        return services;
    }
}
