using System.Net;
using System.Text.Json;
using MawMedia.Models;
using MawMedia.ReverseGeocodeWorker;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using NodaTime;

namespace MawMedia.Services.Tests;

// the reverse geocode job: reading google's answer (recorded in google/*.json,
// carried over from the ReverseGeocode tool it replaces), and one pass - what it
// looks up, what it records, and how it stops.  the database is an in-memory
// stand-in; LocationRepositoryTests covers the real functions
public class ReverseGeocodeTests
{
    static readonly Instant LookupDate = Instant.FromUtc(2026, 12, 21, 2, 12);

    static readonly Location Westminster = new(Guid.CreateVersion7(), 51.501100m, -0.121800m);
    static readonly Location Shibuya = new(Guid.CreateVersion7(), 35.659500m, 139.700600m);

    [Fact]
    public void ConvertsAResponseToMetadata()
    {
        var result = Build("reverse-geocode-westminster-pier.json");
        var metadata = MetadataAdapter.ToLocationMetadata(Westminster, result, LookupDate);

        Assert.Equal(Westminster.Id, metadata.LocationId);
        Assert.Equal(LookupDate, metadata.LookupDate);
        Assert.Equal("Westminster Pier, London SW1A 2JH, UK", metadata.FormattedAddress);
        Assert.Equal("England", metadata.AdministrativeAreaLevel1);
        Assert.Equal("Greater London", metadata.AdministrativeAreaLevel2);
        Assert.Null(metadata.AdministrativeAreaLevel3);
        Assert.Equal("United Kingdom", metadata.Country);
        Assert.Equal("London", metadata.Locality);
        Assert.Null(metadata.Neighborhood);
        Assert.Equal("SW1A 2JH", metadata.PostalCode);
        Assert.Null(metadata.PostalCodeSuffix);
        Assert.Equal("Westminster Pier", metadata.Premise);
        Assert.Equal("Westminster Bridge", metadata.Route);
        Assert.Null(metadata.StreetNumber);
        Assert.Null(metadata.SubLocalityLevel1);
        Assert.Null(metadata.SubLocalityLevel2);
        Assert.Null(metadata.SubPremise);

        // titled as the ReverseGeocode tool recorded them, so old and new rows agree
        var poi = Assert.Single(metadata.PointsOfInterest);
        Assert.Equal(new PointOfInterest("Transit Station", "Westminster Pier"), poi);
    }

    [Fact]
    public void FieldsResolveWhateverOrderGoogleListsTypesIn()
    {
        var result = Build("reverse-geocode-shibuya.json");
        var metadata = MetadataAdapter.ToLocationMetadata(Shibuya, result, LookupDate);

        // every component lists its `types` in an order google is free to return but
        // that a joined-tuple key would not match
        Assert.Equal("Tokyo", metadata.AdministrativeAreaLevel1);
        Assert.Equal("Shibuya", metadata.SubLocalityLevel1);
        Assert.Equal("Japan", metadata.Country);

        // two distinct pois sharing the same types, listed in a different order each time
        Assert.Equal(2, metadata.PointsOfInterest.Count());
        Assert.All(metadata.PointsOfInterest, poi => Assert.Equal("Tourist Attraction", poi.Type));
        Assert.Contains(metadata.PointsOfInterest, poi => poi.Name == "Shibuya Crossing");
        Assert.Contains(metadata.PointsOfInterest, poi => poi.Name == "Hachiko Statue");
    }

    [Fact]
    public void ComponentTypesNeverReadAreDropped()
    {
        var result = Build("reverse-geocode-westminster-pier.json");

        Assert.All(result.Details.Keys, key => Assert.Contains(key, MetadataAdapter.RelevantTypes));

        // all present in the payload, none of them ever read
        Assert.DoesNotContain("political", result.Details.Keys);
        Assert.DoesNotContain("postal_town", result.Details.Keys);
        Assert.DoesNotContain("plus_code", result.Details.Keys);
        Assert.DoesNotContain("establishment", result.Details.Keys);

        // pois live outside Details, so filtering it does not lose them
        Assert.Single(result.PointsOfInterest);
    }

    [Fact]
    public async Task TheClientAsksForTheLocationWithTheKeyAndAnInvariantDecimalPoint()
    {
        var handler = new Replay(_ => Replay.File("reverse-geocode-westminster-pier.json", "google"));
        var client = Client(handler);

        var culture = Thread.CurrentThread.CurrentCulture;

        try
        {
            // a culture with a decimal comma - the request must not use it
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");

            var result = await client.ReverseGeocode(51.501100m, -0.121800m, TestContext.Current.CancellationToken);

            Assert.Equal("OK", result.Status);
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = culture;
        }

        var query = Assert.Single(handler.Requests).Query;
        Assert.Contains("latlng=51.501100%2C-0.121800", query);
        Assert.Contains("key=test-key", query);
    }

    [Fact]
    public async Task APassRecordsEachLocationGoogleAnswers()
    {
        var repo = new FakeRepository { Waiting = [Westminster, Shibuya] };
        var handler = new Replay(Respond);

        var pass = await Run(repo, handler);

        Assert.Equal(new ReverseGeocodePass(2, 2, 2, 0, 0, null), pass);
        Assert.Equal([Westminster.Id, Shibuya.Id], repo.Saved.Select(m => m.LocationId));
        Assert.All(repo.Saved, m => Assert.Equal(LookupDate, m.LookupDate));
    }

    [Fact]
    public async Task APassLooksUpNoMoreThanItsLimit()
    {
        var repo = new FakeRepository { Waiting = [Westminster, Shibuya] };
        var handler = new Replay(Respond);

        var pass = await Run(repo, handler, maxLookups: 1);

        // the rest wait for the next pass
        Assert.Equal(new ReverseGeocodePass(2, 1, 1, 0, 0, null), pass);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task ALookupThatIsNotOkIsSkippedNotRecorded()
    {
        var repo = new FakeRepository { Waiting = [Westminster, Shibuya] };
        var handler = new Replay(request => IsWestminster(request)
            ? Replay.Json("""{"results":[],"status":"ZERO_RESULTS"}""")
            : Respond(request));

        var pass = await Run(repo, handler);

        // recording it would mark the location looked up, and it would never be tried again
        Assert.Equal(new ReverseGeocodePass(2, 2, 1, 1, 0, null), pass);
        Assert.Equal(Shibuya.Id, Assert.Single(repo.Saved).LocationId);
    }

    [Theory]
    [InlineData("OVER_QUERY_LIMIT")]
    [InlineData("OVER_DAILY_LIMIT")]
    [InlineData("REQUEST_DENIED")]
    public async Task AStatusEveryLookupWouldShareEndsThePass(string status)
    {
        var repo = new FakeRepository { Waiting = [Westminster, Shibuya] };
        var handler = new Replay(_ => Replay.Json($$"""{"results":[],"status":"{{status}}"}"""));

        var pass = await Run(repo, handler);

        Assert.Equal(new ReverseGeocodePass(2, 1, 0, 0, 0, status), pass);
        Assert.Empty(repo.Saved);
    }

    [Fact]
    public async Task AFailedRequestIsCountedAndThePassGoesOn()
    {
        var repo = new FakeRepository { Waiting = [Westminster, Shibuya] };
        var handler = new Replay(request => IsWestminster(request)
            ? new HttpResponseMessage(HttpStatusCode.BadGateway)
            : Respond(request));

        var pass = await Run(repo, handler);

        Assert.Equal(new ReverseGeocodePass(2, 2, 1, 0, 1, null), pass);
        Assert.Equal(Shibuya.Id, Assert.Single(repo.Saved).LocationId);
    }

    [Fact]
    public async Task AFailedWriteIsCountedAndThePassGoesOn()
    {
        var repo = new FakeRepository { Waiting = [Westminster, Shibuya], FailFor = Westminster.Id };
        var handler = new Replay(Respond);

        var pass = await Run(repo, handler);

        Assert.Equal(new ReverseGeocodePass(2, 2, 1, 0, 1, null), pass);
        Assert.Equal(Shibuya.Id, Assert.Single(repo.Saved).LocationId);
    }

    static ReverseGeocodeResult Build(string fixture)
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "google", fixture));
        var response = JsonSerializer.Deserialize<ReverseGeocodeResponse>(json);

        Assert.NotNull(response);

        return GoogleGeocodeClient.BuildResult(response, MetadataAdapter.RelevantTypes);
    }

    static bool IsWestminster(HttpRequestMessage request) =>
        request.RequestUri!.Query.Contains("latlng=51.5", StringComparison.Ordinal);

    static HttpResponseMessage Respond(HttpRequestMessage request) =>
        Replay.File(
            IsWestminster(request) ? "reverse-geocode-westminster-pier.json" : "reverse-geocode-shibuya.json",
            "google"
        );

    static ReverseGeocodeConfig Config(int maxLookups = 300) => new()
    {
        MaxLookupsPerRun = maxLookups,
        GoogleApiKey = "test-key",
        UserId = Constants.USER_ADMIN
    };

    static GoogleGeocodeClient Client(Replay handler, ReverseGeocodeConfig? config = null) =>
        new(new HttpClient(handler), Options.Create(config ?? Config()));

    static Task<ReverseGeocodePass> Run(FakeRepository repo, Replay handler, int maxLookups = 300)
    {
        var config = Config(maxLookups);

        var updater = new ReverseGeocodeUpdater(
            new FakeLogger<ReverseGeocodeUpdater>(),
            new Snapshot<ReverseGeocodeConfig>(config),
            repo,
            Client(handler, config),
            new FixedClock(LookupDate)
        );

        return updater.RunAsync(TestContext.Current.CancellationToken);
    }

    sealed class FixedClock(Instant now)
        : IClock
    {
        public Instant GetCurrentInstant() => now;
    }

    sealed class Snapshot<T>(T value)
        : IOptionsSnapshot<T>
        where T : class
    {
        public T Value => value;
        public T Get(string? name) => value;
    }

    sealed class FakeRepository
        : ILocationRepository
    {
        public List<Location> Waiting { get; init; } = [];
        public Guid? FailFor { get; init; }

        public List<LocationMetadata> Saved { get; } = [];

        public Task<IEnumerable<Location>> GetLocationsWithoutMetadata(Guid userId, CancellationToken token = default) =>
            Task.FromResult<IEnumerable<Location>>(Waiting);

        // like the real repository, a refused write throws
        public Task<bool> SetLocationMetadata(Guid userId, LocationMetadata metadata, CancellationToken token = default)
        {
            if (metadata.LocationId == FailFor)
            {
                throw new ApplicationException("unable to set location metadata");
            }

            Saved.Add(metadata);

            return Task.FromResult(true);
        }
    }
}
