using Dapper;
using MawMedia.Services.Abstractions;
using MawMedia.Services.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace MawMedia.Services;

public static class IServiceCollectionExtensions
{
    public static IServiceCollection AddMediaServices(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        ArgumentNullException.ThrowIfNull(configuration);

        DefaultTypeMap.MatchNamesWithUnderscores = true;
        SqlMapper.AddTypeHandler(InstantHandler.Default);
        //SqlMapper.AddTypeMap(typeof(string), System.Data.DbType.AnsiString);

        services
            .Configure<AssetConfig>(configuration.GetSection("Assets"))
            .Configure<CategoryDownloadConfig>(configuration.GetSection("CategoryDownload"))
            .Configure<FaceImageConfig>(configuration.GetSection("Faces"))
            .Configure<PlaceCoverConfig>(configuration.GetSection("PlaceCovers"))
            .Configure<UploadConfig>(configuration.GetSection("Upload"))
            .AddScoped<IAuthRepository, AuthRepository>()
            .AddScoped<ICategoryRepository, CategoryRepository>()
            .AddScoped<IConfigRepository, ConfigRepository>()
            .AddScoped<IFaceRepository, FaceRepository>()
            .AddScoped<ILandmarkRepository, LandmarkRepository>()
            .AddScoped<ILocationRepository, LocationRepository>()
            .AddScoped<IMediaRepository, MediaRepository>()
            .AddScoped<IPlaceRepository, PlaceRepository>()
            .AddScoped<IStatRepository, StatRepository>()
            .AddSingleton<IAssetPathBuilder, AssetPathBuilder>()
            .AddSingleton<IFaceImageStore, FaceImageStore>()
            .AddSingleton<IPlaceCoverStore, PlaceCoverStore>()
            .AddSingleton<IZipFileWriter, CategoryZipFileWriter>()
            .AddSingleton<IUploadService, UploadService>()
            .AddHostedService<CategoryDownloadCleaner>();

        return services;
    }
}
