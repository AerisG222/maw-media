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

        ConfigureDapper();

        services
            .Configure<AssetConfig>(configuration.GetSection("Assets"))
            .Configure<CategoryDownloadConfig>(configuration.GetSection("CategoryDownload"))
            .Configure<FaceImageConfig>(configuration.GetSection("Faces"))
            .Configure<PlaceCoverConfig>(configuration.GetSection("PlaceCovers"))
            .Configure<UploadConfig>(configuration.GetSection("Upload"))
            .AddScoped<IAccessRepository, AccessRepository>()
            .AddScoped<IAuthRepository, AuthRepository>()
            .AddScoped<ICategoryRepository, CategoryRepository>()
            .AddScoped<IConfigRepository, ConfigRepository>()
            .AddScoped<IFaceRepository, FaceRepository>()
            .AddScoped<IInvitationRepository, InvitationRepository>()
            .AddScoped<ILandmarkRepository, LandmarkRepository>()
            .AddScoped<ILocationRepository, LocationRepository>()
            .AddScoped<IMediaRepository, MediaRepository>()
            .AddScoped<IPlaceRepository, PlaceRepository>()
            .AddScoped<IProcessingRepository, ProcessingRepository>()
            .AddScoped<ISharedRepository, SharedRepository>()
            .AddScoped<IShareLinkRepository, ShareLinkRepository>()
            .AddScoped<ISharingRepository, SharingRepository>()
            .AddScoped<ISignInRepository, SignInRepository>()
            .AddScoped<IStatRepository, StatRepository>()
            .AddScoped<ISubmissionRepository, SubmissionRepository>()
            .AddScoped<IUploadRepository, UploadRepository>()
            .AddSingleton<IAssetPathBuilder, AssetPathBuilder>()
            .AddSingleton<IFaceImageStore, FaceImageStore>()
            .AddSingleton<IPlaceCoverStore, PlaceCoverStore>()
            .AddSingleton<IZipFileWriter, CategoryZipFileWriter>()
            .AddSingleton<IUploadService, UploadService>()
            .AddSingleton<SearchRefresher>()
            // the one that is asked has to be the one that runs
            .AddSingleton<ISearchRefresher>(services => services.GetRequiredService<SearchRefresher>())
            .AddHostedService(services => services.GetRequiredService<SearchRefresher>())
            .AddSingleton<ProcessingStore>()
            .AddSingleton<UploadStore>()
            .AddSingleton<UploadChecker>()
            .AddSingleton<IUploadChecker>(services => services.GetRequiredService<UploadChecker>())
            .AddHostedService(services => services.GetRequiredService<UploadChecker>())
            .AddHostedService<CategoryDownloadCleaner>();

        return services;
    }

    // what the jobs (MawMedia.Jobs) read and write through: the repositories they
    // use, rather than everything above - which brings the api's auth client,
    // file stores and download cleaner with it
    public static IServiceCollection AddJobRepositories(this IServiceCollection services)
    {
        ConfigureDapper();

        services
            .AddScoped<ILandmarkRepository, LandmarkRepository>()
            .AddScoped<ILocationRepository, LocationRepository>()
            .AddScoped<IMediaRepository, MediaRepository>()
            .AddSingleton<IAssetPathBuilder, AssetPathBuilder>();

        return services;
    }

    // process wide, and the same for every caller - setting it twice is harmless.
    //
    // the tests call this rather than registering handlers of their own: as the setting is
    // process wide, one that only the tests registered would also be there for the api under
    // test, and hide that the real one goes without
    internal static void ConfigureDapper()
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
        SqlMapper.AddTypeHandler(InstantHandler.Default);
        SqlMapper.AddTypeHandler(LocalDateHandler.Default);
        //SqlMapper.AddTypeMap(typeof(string), System.Data.DbType.AnsiString);
    }
}
