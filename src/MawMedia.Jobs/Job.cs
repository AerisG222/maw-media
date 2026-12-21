using System.Diagnostics.CodeAnalysis;
using MawMedia.LandmarkWorker;
using MawMedia.LocationCorrectionWorker;
using MawMedia.ReverseGeocodeWorker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MawMedia.Jobs;

// the jobs, by the name the command line and the systemd units use
internal sealed record Job(
    string Name,
    Func<IServiceProvider, ILogger, CancellationToken, Task<int>> Run
)
{
    static readonly Job[] All =
    [
        new("landmarks", RunLandmarks),
        new("location-correction", RunLocationCorrection),
        new("reverse-geocode", RunReverseGeocode)
    ];

    public static IEnumerable<string> Names => All.Select(j => j.Name);

    public static bool TryGet(string name, [NotNullWhen(true)] out Job? job)
    {
        job = All.FirstOrDefault(j => j.Name == name);

        return job != null;
    }

    static async Task<int> RunLandmarks(IServiceProvider services, ILogger log, CancellationToken token)
    {
        if (services.GetRequiredService<IOptions<LandmarkConfig>>().Value.UserId == Guid.Empty)
        {
            log.LogError("landmarks needs an admin: set Landmarks:UserId or LocationCorrection:UserId.");
            return 1;
        }

        var pass = await services.GetRequiredService<ILandmarkUpdater>().RunAsync(token);

        log.LogInformation(
            "Landmark pass: {Requests} requests, {Classes} classes fetched, {Cells} cells looked up, {Failed} failed{Stopped}.",
            pass.Requests,
            pass.ClassesFetched,
            pass.CellsLookedUp,
            pass.CellsFailed,
            pass.StoppedBecause == null ? "" : $", stopped early: {pass.StoppedBecause}"
        );

        return 0;
    }

    static async Task<int> RunLocationCorrection(IServiceProvider services, ILogger log, CancellationToken token)
    {
        if (services.GetRequiredService<IOptions<LocationCorrectionConfig>>().Value.UserId == Guid.Empty)
        {
            log.LogError("location-correction needs an admin: set LocationCorrection:UserId.");
            return 1;
        }

        await services.GetRequiredService<ILocationFixer>().FixAsync(token);

        log.LogInformation("Location correction pass finished.");

        return 0;
    }

    static async Task<int> RunReverseGeocode(IServiceProvider services, ILogger log, CancellationToken token)
    {
        var config = services.GetRequiredService<IOptions<ReverseGeocodeConfig>>().Value;

        if (config.UserId == Guid.Empty)
        {
            log.LogError("reverse-geocode needs an admin: set ReverseGeocode:UserId or LocationCorrection:UserId.");
            return 1;
        }

        if (string.IsNullOrWhiteSpace(config.GoogleApiKey))
        {
            log.LogError("reverse-geocode needs a google api key: set ReverseGeocode:GoogleApiKey.");
            return 1;
        }

        var pass = await services.GetRequiredService<IReverseGeocodeUpdater>().RunAsync(token);

        log.LogInformation(
            "Reverse geocode pass: {Waiting} locations waiting, {Lookups} looked up, {Saved} saved, {Skipped} skipped, {Failed} failed{Stopped}.",
            pass.Waiting,
            pass.Lookups,
            pass.Saved,
            pass.Skipped,
            pass.Failed,
            pass.StoppedBecause == null ? "" : $", stopped early: {pass.StoppedBecause}"
        );

        // as the ReverseGeocode tool did: a failure shows as a failed unit, so it is seen
        return pass.Failed > 0 ? 1 : 0;
    }
}
