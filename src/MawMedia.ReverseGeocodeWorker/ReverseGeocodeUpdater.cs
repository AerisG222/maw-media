using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NodaTime;

namespace MawMedia.ReverseGeocodeWorker;

public interface IReverseGeocodeUpdater
{
    Task<ReverseGeocodePass> RunAsync(CancellationToken token = default);
}

// what one pass did, for the log and for tests
public sealed record ReverseGeocodePass(
    int Waiting,
    int Lookups,
    int Saved,
    int Skipped,
    int Failed,
    string? StoppedBecause
);

// one pass of reverse geocoding: look up at most MaxLookupsPerRun of the locations
// that have no metadata yet, and record what google says about each.  ported from
// the ReverseGeocode tool, which did the same through the api.
//
// how each outcome is handled:
//   - a lookup that is not OK (ZERO_RESULTS, INVALID_REQUEST, ...) is skipped, not
//     recorded - recording it would stamp the location as looked up, with nothing,
//     and it would never be tried again;
//   - a status that says every lookup will fail the same way (over quota, a key that
//     is refused) ends the pass, rather than spending the rest of it;
//   - a failed request, or a failed write, counts as a failure and the pass goes on:
//     one bad location should not cost the rest of the run, and a written lookup has
//     already been paid for
internal sealed class ReverseGeocodeUpdater
    : IReverseGeocodeUpdater
{
    static readonly HashSet<string> StopStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "OVER_QUERY_LIMIT",
        "OVER_DAILY_LIMIT",
        "REQUEST_DENIED"
    };

    readonly ILogger<ReverseGeocodeUpdater> _log;
    readonly ReverseGeocodeConfig _config;
    readonly ILocationRepository _repository;
    readonly IGoogleGeocodeClient _client;
    readonly IClock _clock;

    public ReverseGeocodeUpdater(
        ILogger<ReverseGeocodeUpdater> log,
        IOptionsSnapshot<ReverseGeocodeConfig> config,
        ILocationRepository repository,
        IGoogleGeocodeClient client
    ) : this(log, config, repository, client, SystemClock.Instance)
    {

    }

    internal ReverseGeocodeUpdater(
        ILogger<ReverseGeocodeUpdater> log,
        IOptionsSnapshot<ReverseGeocodeConfig> config,
        ILocationRepository repository,
        IGoogleGeocodeClient client,
        IClock clock
    )
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(clock);

        _log = log;
        _config = config.Value;
        _repository = repository;
        _client = client;
        _clock = clock;
    }

    public async Task<ReverseGeocodePass> RunAsync(CancellationToken token = default)
    {
        var locations = (await _repository.GetLocationsWithoutMetadata(_config.UserId, token)).ToList();

        int lookups = 0, saved = 0, skipped = 0, failed = 0;
        string? stoppedBecause = null;

        foreach (var location in locations.Take(_config.MaxLookupsPerRun))
        {
            token.ThrowIfCancellationRequested();

            ReverseGeocodeResult result;

            try
            {
                lookups++;
                result = await _client.ReverseGeocode(location.Latitude, location.Longitude, token);
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                _log.LogWarning(ex, "Reverse geocode request failed for location {Location}.", location.Id);
                failed++;
                continue;
            }

            if (!string.Equals(result.Status, "OK", StringComparison.OrdinalIgnoreCase))
            {
                if (result.Status != null && StopStatuses.Contains(result.Status))
                {
                    _log.LogWarning("Google answered {Status} - stopping until the next pass.", result.Status);
                    stoppedBecause = result.Status;
                    break;
                }

                _log.LogInformation("Skipping location {Location}: reverse geocode returned {Status}.", location.Id, result.Status);
                skipped++;
                continue;
            }

            var metadata = MetadataAdapter.ToLocationMetadata(location, result, _clock.GetCurrentInstant());

            try
            {
                if (await _repository.SetLocationMetadata(_config.UserId, metadata, token))
                {
                    saved++;
                }
                else
                {
                    _log.LogWarning("Unable to record metadata for location {Location}.", location.Id);
                    failed++;
                }
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                _log.LogWarning(ex, "Unable to record metadata for location {Location}.", location.Id);
                failed++;
            }
        }

        return new ReverseGeocodePass(locations.Count, lookups, saved, skipped, failed, stoppedBecause);
    }
}
