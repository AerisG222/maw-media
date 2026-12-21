using MawMedia.Models;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MawMedia.LandmarkWorker;

internal interface ILandmarkUpdater
{
    Task<LandmarkPass> RunAsync(CancellationToken token = default);
}

// what one pass did, for the log and for tests
internal sealed record LandmarkPass(
    int Requests,
    int ClassesFetched,
    int CellsLookedUp,
    int CellsFailed,
    string? StoppedBecause
);

// one pass of the landmark worker: spend at most MaxRequestsPerRun requests,
// then stop, leaving whatever is left for the next pass.  see docs/landmarks.md,
// "The worker".
//
// classes go first.  they are cheap - fifty to a request - and they are what
// decides whether landmarks already recorded are shown, so a pass never leaves
// those waiting behind new cells.
//
// and a cell is not finished until the classes it brought in are fetched too.
// a landmark of a class nobody has fetched yet is shown however noisy the class,
// and the type review can only name it by its id - left for the next pass, that
// was an hour of both.  it costs little: only classes new to the database are
// asked for, and only two levels of them (see media.get_landmark_classes_to_fetch),
// so once an area's common classes are known most cells add none.
//
// how a failure ends:
//   - 429: the pass stops.  the budget is the backoff;
//   - the request itself failed (network, timeout, a 5xx): the pass stops too.
//     it says nothing about the cell, so marking the cell failed would only push
//     a good cell into backoff - and the next cell would most likely fail the
//     same way;
//   - a response that came back but cannot be used: that cell is marked failed,
//     to be tried again after its backoff, and the pass moves on.
// a cell whose lookup is interrupted is not marked at all, so it stays at the
// front of the next batch.
internal sealed class LandmarkUpdater
    : ILandmarkUpdater
{
    readonly ILogger<LandmarkUpdater> _log;
    readonly LandmarkConfig _config;
    readonly ILandmarkRepository _repository;
    readonly IWikimediaClient _client;

    public LandmarkUpdater(
        ILogger<LandmarkUpdater> log,
        IOptionsSnapshot<LandmarkConfig> config,
        ILandmarkRepository repository,
        IWikimediaClient client
    )
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(client);

        _log = log;
        _config = config.Value;
        _repository = repository;
        _client = client;
    }

    public async Task<LandmarkPass> RunAsync(CancellationToken token = default)
    {
        var pass = new Pass(_config.MaxRequestsPerRun);

        try
        {
            await FetchClasses(pass, token);
            await LookupCells(pass, token);
        }
        catch (WikimediaRateLimitedException ex)
        {
            _log.LogWarning("Wikimedia rate limited the landmark pass (retry after {RetryAfter}) - stopping until the next pass.", ex.RetryAfter);
            pass.StoppedBecause = "rate limited";
        }
        catch (HttpRequestException ex)
        {
            _log.LogWarning(ex, "A wikimedia request failed - stopping until the next pass.");
            pass.StoppedBecause = "request failed";
        }
        catch (OperationCanceledException ex) when (!token.IsCancellationRequested)
        {
            // HttpClient's own timeout, not a shutdown
            _log.LogWarning(ex, "A wikimedia request timed out - stopping until the next pass.");
            pass.StoppedBecause = "request timed out";
        }

        return pass.ToResult();
    }

    // finishingCell: fetching the classes a cell just brought in, which, like the
    // rest of the cell, is done even past the budget - and is bounded, as only
    // that cell's new classes and their parents can be waiting by then
    async Task FetchClasses(Pass pass, CancellationToken token, bool finishingCell = false)
    {
        while (finishingCell || pass.Remaining > 0)
        {
            var ids = await _repository.GetClassesToFetch(_config.UserId, IWikimediaClient.MAX_IDS_PER_REQUEST, token);

            if (ids.Count == 0)
            {
                return;
            }

            pass.Requests++;
            var items = (await _client.GetItems(ids, withLabels: true, token))
                .ToDictionary(i => i.RequestedId);

            // a class wikidata no longer has is recorded with nothing known about
            // it, so it is marked fetched and not asked for again every pass
            var classes = ids
                .Select(id => items.TryGetValue(id, out var item)
                    ? new LandmarkClassFound(id, item.Label, item.SubclassOf)
                    : new LandmarkClassFound(id, null, []))
                .ToList();

            var result = await _repository.SetClasses(_config.UserId, classes, token);

            if (result != 0)
            {
                // the same classes would come back next time round - stop rather than spin
                _log.LogError("Unable to record landmark classes (result {Result}).", result);
                return;
            }

            pass.ClassesFetched += classes.Count;
        }
    }

    async Task LookupCells(Pass pass, CancellationToken token)
    {
        if (pass.Remaining <= 0)
        {
            return;
        }

        // every cell costs at least one request, so there is no point asking for more
        var cells = await _repository.GetCellsToLookup(_config.UserId, pass.Remaining, _config.RefreshAfterDays, token);

        foreach (var cell in cells)
        {
            if (pass.Remaining <= 0)
            {
                return;
            }

            await LookupCell(pass, cell, token);
        }
    }

    // a cell in progress is finished even if its items take the pass a request
    // or two past its budget - half a cell is not worth keeping
    async Task LookupCell(Pass pass, LandmarkCell cell, CancellationToken token)
    {
        List<LandmarkFound> landmarks;

        try
        {
            pass.Requests++;
            var articles = (await _client.SearchNearby(cell, _config.SearchRadiusInMeters, token))
                .DistinctBy(a => a.WikidataId)
                .ToList();

            var items = new Dictionary<string, WikidataItem>();

            foreach (var chunk in articles.Chunk(IWikimediaClient.MAX_IDS_PER_REQUEST))
            {
                pass.Requests++;

                foreach (var item in await _client.GetItems([.. chunk.Select(a => a.WikidataId)], withLabels: false, token))
                {
                    items[item.RequestedId] = item;
                }
            }

            landmarks = articles
                .Select(a =>
                {
                    items.TryGetValue(a.WikidataId, out var item);

                    return new LandmarkFound(
                        a.WikidataId,
                        a.Title,
                        a.Latitude,
                        a.Longitude,
                        item?.Began,
                        item?.Ended,
                        item?.InstanceOf ?? []
                    );
                })
                .ToList();
        }
        catch (WikimediaResponseException ex)
        {
            _log.LogWarning(ex, "Unable to look up landmarks for a cell - it will be retried after its backoff.");

            await _repository.SetCellFailure(_config.UserId, cell, ex.Message, token);
            pass.CellsFailed++;

            return;
        }

        var result = await _repository.SetCellResult(_config.UserId, cell, landmarks, token);

        if (result != 0)
        {
            _log.LogError("Unable to record a cell's landmarks (result {Result}).", result);

            await _repository.SetCellFailure(_config.UserId, cell, $"unable to record result: {result}", token);
            pass.CellsFailed++;

            return;
        }

        pass.CellsLookedUp++;

        await FetchClasses(pass, token, finishingCell: true);
    }

    sealed class Pass(int budget)
    {
        public int Requests { get; set; }
        public int ClassesFetched { get; set; }
        public int CellsLookedUp { get; set; }
        public int CellsFailed { get; set; }
        public string? StoppedBecause { get; set; }

        public int Remaining => budget - Requests;

        public LandmarkPass ToResult() => new(Requests, ClassesFetched, CellsLookedUp, CellsFailed, StoppedBecause);
    }
}
