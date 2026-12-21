using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MawMedia.LandmarkWorker;

// finds the landmarks near where photographs were taken, a budgeted pass at a
// time - built the way LocationCorrectionWorker is.  see docs/landmarks.md
internal sealed class LandmarkWorker
    : BackgroundService
{
    readonly ILogger _log;
    readonly IServiceProvider _services;
    readonly IOptionsMonitor<LandmarkConfig> _config;

    public LandmarkWorker(
        ILogger<LandmarkWorker> log,
        IServiceProvider services,
        IOptionsMonitor<LandmarkConfig> config
    )
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(config);

        _log = log;
        _services = services;
        _config = config;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_config.CurrentValue.Enabled)
        {
            _log.LogInformation("LandmarkWorker is disabled (Landmarks:Enabled).");
            return;
        }

        if (_config.CurrentValue.UserId == Guid.Empty)
        {
            _log.LogWarning("LandmarkWorker is enabled but has no Landmarks:UserId - not starting.");
            return;
        }

        _log.LogInformation("LandmarkWorker running at: {Time}", DateTimeOffset.Now);

        while (!stoppingToken.IsCancellationRequested)
        {
            var pollTimeMinutes = _config.CurrentValue.PollIntervalInMinutes;

            try
            {
                using var scope = _services.CreateScope();
                var updater = scope.ServiceProvider.GetRequiredService<ILandmarkUpdater>();

                var pass = await updater.RunAsync(stoppingToken);

                _log.LogInformation(
                    "Landmark pass: {Requests} requests, {Classes} classes fetched, {Cells} cells looked up, {Failed} failed{Stopped}.",
                    pass.Requests,
                    pass.ClassesFetched,
                    pass.CellsLookedUp,
                    pass.CellsFailed,
                    pass.StoppedBecause == null ? "" : $", stopped early: {pass.StoppedBecause}"
                );
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "An error occurred while looking up landmarks.");
            }

            _log.LogInformation("Pausing for {Interval} mins...", pollTimeMinutes);
            await Task.Delay(TimeSpan.FromMinutes(pollTimeMinutes), stoppingToken);
        }

        _log.LogInformation("LandmarkWorker stopping at: {Time}", DateTimeOffset.Now);
    }
}
