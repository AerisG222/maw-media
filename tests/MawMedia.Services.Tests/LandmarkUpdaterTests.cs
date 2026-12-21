using System.Net;
using MawMedia.LandmarkWorker;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;

namespace MawMedia.Services.Tests;

// one pass of the landmark worker: what it asks for, what it records, and how
// it stops.  wikimedia is replayed from wikimedia/*.json and the database is an
// in-memory stand-in - LandmarkTests covers the real functions.
public class LandmarkUpdaterTests
{
    static readonly LandmarkCell CellA = new(42.053m, -70.189m);
    static readonly LandmarkCell CellB = new(42.054m, -70.189m);
    static readonly LandmarkCell CellC = new(42.055m, -70.189m);

    [Fact]
    public async Task ACellIsLookedUpAndRecordedWithItsLandmarks()
    {
        var repo = new FakeRepository { Cells = [CellA] };
        var handler = Wikimedia();

        var pass = await Run(repo, handler);

        // the cell, its landmarks' items, then the classes they brought in and
        // those classes' parents - fetched before the pass moves on
        Assert.Equal(new LandmarkPass(4, 20, 1, 0, null), pass);
        Assert.Contains("generator=geosearch", handler.Requests[0].AbsoluteUri);
        Assert.DoesNotContain("labels", handler.Requests[1].AbsoluteUri);
        Assert.Contains("labels", handler.Requests[2].AbsoluteUri);
        Assert.Contains("labels", handler.Requests[3].AbsoluteUri);
        Assert.Equal("tower", repo.Classes["Q12518"].Label);

        var (cell, landmarks) = Assert.Single(repo.Results);
        Assert.Equal(CellA, cell);
        Assert.Equal(4, landmarks.Count);

        var monument = landmarks.Single(l => l.WikidataId == "Q886957");
        Assert.Equal("Pilgrim Monument", monument.Title);
        Assert.Equal(["Q4989906", "Q12518"], monument.Classes);
        Assert.Equal(1910, monument.Began?.Date.Year);
    }

    [Fact]
    public async Task ACellWithNothingNearIsRecordedWithoutAskingWikidata()
    {
        var repo = new FakeRepository { Cells = [CellA] };
        var handler = new Replay(_ => Replay.Json("""{"batchcomplete":true}"""));

        var pass = await Run(repo, handler);

        Assert.Equal(1, pass.Requests);
        Assert.Empty(Assert.Single(repo.Results).Landmarks);
    }

    [Fact]
    public async Task ClassesAreFetchedBeforeCells()
    {
        var repo = new FakeRepository
        {
            Cells = [CellA],
            ClassesToFetch = ["Q12518", "Q16970", "Q4989906", "Q7075", "Q856584", "Q9826", "Q999999999"]
        };
        var handler = Wikimedia();

        var pass = await Run(repo, handler);

        // the classes waiting, then the cell - whose landmarks' classes are all
        // known by then, so only their parents are left to fetch after it
        Assert.Equal(new LandmarkPass(4, 21, 1, 0, null), pass);
        Assert.Contains("labels", handler.Requests[0].AbsoluteUri);
        Assert.Contains("generator=geosearch", handler.Requests[1].AbsoluteUri);
        Assert.Contains("labels", handler.Requests[3].AbsoluteUri);

        Assert.Equal("tower", repo.Classes["Q12518"].Label);

        // a class wikidata does not have is still recorded, so it is not asked
        // for again every pass
        Assert.Equal(new LandmarkClassFound("Q999999999", null, []), repo.Classes["Q999999999"]);
    }

    [Fact]
    public async Task OnlyClassesNewToTheDatabaseAreFetchedAfterACell()
    {
        var repo = new FakeRepository { Cells = [CellA, CellB] };
        var handler = Wikimedia();

        var pass = await Run(repo, handler);

        // the second cell has the same landmarks, so it brings in nothing new
        Assert.Equal(new LandmarkPass(6, 20, 2, 0, null), pass);
    }

    [Fact]
    public async Task APassStopsOnceItsBudgetIsSpent()
    {
        var repo = new FakeRepository { Cells = [CellA, CellB, CellC] };
        var handler = Wikimedia();

        var pass = await Run(repo, handler, maxRequests: 3);

        // the first cell, with its new classes, is finished even though that
        // takes the pass past its budget, and the rest are left for next time
        Assert.Equal(new LandmarkPass(4, 20, 1, 0, null), pass);
        Assert.Equal(3, repo.CellLimitAskedFor);
        Assert.Equal(CellA, Assert.Single(repo.Results).Cell);
    }

    [Fact]
    public async Task TooManyRequestsEndsThePassWithoutMarkingTheCell()
    {
        var repo = new FakeRepository { Cells = [CellA, CellB] };
        var handler = new Replay(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests));

        var pass = await Run(repo, handler);

        Assert.Equal("rate limited", pass.StoppedBecause);
        Assert.Single(handler.Requests);
        Assert.Empty(repo.Results);
        Assert.Empty(repo.Failures);
    }

    [Fact]
    public async Task AFailedRequestEndsThePassWithoutMarkingTheCell()
    {
        var repo = new FakeRepository { Cells = [CellA, CellB] };
        var handler = new Replay(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));

        var pass = await Run(repo, handler);

        Assert.Equal("request failed", pass.StoppedBecause);
        Assert.Single(handler.Requests);
        Assert.Empty(repo.Failures);
    }

    [Fact]
    public async Task AnUnusableResponseFailsThatCellAndThePassGoesOn()
    {
        var repo = new FakeRepository { Cells = [CellA, CellB] };
        var calls = 0;
        var handler = new Replay(request => ++calls == 1
            ? Replay.Json("""{"error":{"code":"internal_api_error","info":"oops"}}""")
            : Respond(request));

        var pass = await Run(repo, handler);

        Assert.Equal(new LandmarkPass(5, 20, 1, 1, null), pass);

        var (cell, error) = Assert.Single(repo.Failures);
        Assert.Equal(CellA, cell);
        Assert.Contains("oops", error);
        Assert.Equal(CellB, Assert.Single(repo.Results).Cell);
    }

    static Replay Wikimedia() => new(Respond);

    static HttpResponseMessage Respond(HttpRequestMessage request)
    {
        var url = request.RequestUri!.ToString();

        return url.Contains("generator=geosearch", StringComparison.Ordinal) ? Replay.File("geosearch-provincetown.json")
            : url.Contains("labels", StringComparison.Ordinal) ? Replay.File("classes-provincetown.json")
            : Replay.File("entities-provincetown.json");
    }

    static Task<LandmarkPass> Run(FakeRepository repo, Replay handler, int maxRequests = 300)
    {
        var config = new LandmarkConfig
        {
            MaxRequestsPerRun = maxRequests,
            PerRequestDelayInMillis = 0,
            UserId = Constants.USER_ADMIN
        };

        var updater = new LandmarkUpdater(
            new FakeLogger<LandmarkUpdater>(),
            new Snapshot<LandmarkConfig>(config),
            repo,
            new WikimediaClient(new HttpClient(handler), Options.Create(config))
        );

        return updater.RunAsync(TestContext.Current.CancellationToken);
    }

    sealed class Snapshot<T>(T value)
        : IOptionsSnapshot<T>
        where T : class
    {
        public T Value => value;
        public T Get(string? name) => value;
    }

    sealed class FakeRepository
        : ILandmarkRepository
    {
        public List<LandmarkCell> Cells { get; init; } = [];
        public List<string> ClassesToFetch { get; init; } = [];

        public int? CellLimitAskedFor { get; private set; }
        public List<(LandmarkCell Cell, IReadOnlyList<LandmarkFound> Landmarks)> Results { get; } = [];
        public List<(LandmarkCell Cell, string Error)> Failures { get; } = [];
        public Dictionary<string, LandmarkClassFound> Classes { get; } = [];

        readonly HashSet<string> _used = [];

        void Want(string id)
        {
            if (!ClassesToFetch.Contains(id))
            {
                ClassesToFetch.Add(id);
            }
        }

        public Task<IReadOnlyList<LandmarkCell>> GetCellsToLookup(Guid userId, int limit, int refreshAfterDays, CancellationToken token = default)
        {
            CellLimitAskedFor = limit;

            return Task.FromResult<IReadOnlyList<LandmarkCell>>(Cells.Take(limit).ToList());
        }

        // like the real function: a landmark's classes are recorded unfetched
        public Task<int> SetCellResult(Guid userId, LandmarkCell cell, IReadOnlyList<LandmarkFound> landmarks, CancellationToken token = default)
        {
            Results.Add((cell, landmarks));

            foreach (var c in landmarks.SelectMany(l => l.Classes))
            {
                _used.Add(c);
                Want(c);

                if (Classes.TryGetValue(c, out var known))
                {
                    foreach (var parent in known.Parents)
                    {
                        Want(parent);
                    }
                }
            }

            return Task.FromResult(0);
        }

        public Task<int> SetCellFailure(Guid userId, LandmarkCell cell, string error, CancellationToken token = default)
        {
            Failures.Add((cell, error));

            return Task.FromResult(0);
        }

        // like the real function: only what has not been fetched yet
        public Task<IReadOnlyList<string>> GetClassesToFetch(Guid userId, int limit, CancellationToken token = default) =>
            Task.FromResult<IReadOnlyList<string>>(ClassesToFetch.Where(c => !Classes.ContainsKey(c)).Take(limit).ToList());

        public Task<int> SetClasses(Guid userId, IReadOnlyList<LandmarkClassFound> classes, CancellationToken token = default)
        {
            foreach (var c in classes)
            {
                Classes[c.WikidataId] = c;

                // two levels, as the real function: a used class's parents are
                // wanted, a parent's parents are not
                if (_used.Contains(c.WikidataId))
                {
                    foreach (var parent in c.Parents)
                    {
                        Want(parent);
                    }
                }
            }

            return Task.FromResult(0);
        }

        // the readers' side, which the worker never touches
        public Task<IReadOnlyList<MediaLandmark>> GetMediaLandmarks(Guid userId, Guid mediaId, CancellationToken token = default) =>
            throw new NotSupportedException();

        public Task<string?> GetLandmarkTitle(Guid userId, string landmarkId, CancellationToken token = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<LandmarkType>> GetLandmarkTypes(Guid userId, CancellationToken token = default) =>
            throw new NotSupportedException();

        public Task<int> SetLandmarkTypeHidden(Guid userId, string typeId, bool? hidden, CancellationToken token = default) =>
            throw new NotSupportedException();
    }
}
