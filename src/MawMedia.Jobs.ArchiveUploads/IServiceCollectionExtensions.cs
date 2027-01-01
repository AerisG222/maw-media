using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using MawMedia.Services;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace MawMedia.Jobs.ArchiveUploads;

// one pass of making second copies, for MawMedia.Jobs to run - see UploadArchiver
public static class IServiceCollectionExtensions
{
    public static IServiceCollection AddUploadArchiver(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services
            .Configure<ArchiveConfig>(configuration.GetSection("Archive"))
            .Configure<UploadConfig>(configuration.GetSection("Upload"))
            .AddScoped<IUploadArchiver, UploadArchiver>()
            .AddScoped<IUploadArchiveRepository, UploadArchiveRepository>()
            .AddSingleton<UploadStore>()
            .AddSingleton<IArchiveStore, S3ArchiveStore>()
            .AddSingleton<IAmazonS3>(services =>
            {
                var config = services.GetRequiredService<IOptions<ArchiveConfig>>().Value;

                return new AmazonS3Client(
                    new BasicAWSCredentials(config.AccessKeyId, config.SecretAccessKey),
                    RegionEndpoint.GetBySystemName(config.Region));
            });

        return services;
    }
}
