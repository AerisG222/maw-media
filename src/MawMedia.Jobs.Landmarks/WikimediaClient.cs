using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using MawMedia.Models;
using Microsoft.Extensions.Options;
using NodaTime;

namespace MawMedia.Jobs.Landmarks;

// the two wikimedia apis the worker uses: english wikipedia's geosearch, to find
// what is near a cell, and wikidata's wbgetentities, to learn what those things
// are and when they stood.  see docs/landmarks.md, "Sources".
//
// every request waits PerRequestDelayInMillis first, whichever host it is for,
// so the pace holds however a pass mixes the two.  a 429 is thrown as
// WikimediaRateLimitedException for the pass to stop on, and nothing here
// retries: the typed client is registered without a resilience handler on
// purpose, since retrying a 429 is exactly what the budget is there to avoid.
internal sealed partial class WikimediaClient
    : IWikimediaClient
{
    const string WIKIPEDIA_API = "https://en.wikipedia.org/w/api.php";
    const string WIKIDATA_API = "https://www.wikidata.org/w/api.php";

    // the properties read from an item - see "As of when the photograph was taken"
    const string INSTANCE_OF = "P31";
    const string SUBCLASS_OF = "P279";
    static readonly string[] BEGAN = ["P571", "P1619"];     // inception, opening
    static readonly string[] ENDED = ["P576", "P3999"];     // dissolved / demolished, closure

    // what the schema accepts as a wikidata id (ck_media_landmark$wikidata_id).
    // anything else is dropped here rather than failing the cell's whole write
    [GeneratedRegex("^Q[0-9]+$")]
    private static partial Regex ItemId();

    // +YYYY-MM-DDT..., where a year-precise date has 00 for its month and day
    [GeneratedRegex(@"^([+-])(\d+)-(\d{2})-(\d{2})T")]
    private static partial Regex WikidataTime();

    readonly HttpClient _client;
    readonly TimeSpan _delay;

    public WikimediaClient(HttpClient client, IOptions<LandmarkConfig> config)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(config);

        _client = client;
        _delay = TimeSpan.FromMilliseconds(config.Value.PerRequestDelayInMillis);
    }

    public async Task<IReadOnlyList<NearbyArticle>> SearchNearby(
        LandmarkCell cell,
        int radiusInMeters,
        CancellationToken token = default
    )
    {
        ArgumentNullException.ThrowIfNull(cell);

        // colimit=max: prop=coordinates otherwise stops at 10 pages, and the rest
        // come back without the coordinates the distance is worked out from.
        // ggslimit is generous - a cell in central london has dozens of articles,
        // and one request costs the same however many it returns
        var url = string.Create(
            CultureInfo.InvariantCulture,
            $"{WIKIPEDIA_API}?action=query&format=json&formatversion=2&generator=geosearch" +
            $"&ggscoord={cell.Latitude}%7C{cell.Longitude}&ggsradius={radiusInMeters}&ggslimit=100" +
            $"&prop=coordinates%7Cpageprops&ppprop=wikibase_item&colimit=max"
        );

        using var doc = await Get(url, token);

        return Read(() => ReadNearby(doc.RootElement));
    }

    public async Task<IReadOnlyList<WikidataItem>> GetItems(
        IReadOnlyCollection<string> ids,
        bool withLabels,
        CancellationToken token = default
    )
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ids.Count, IWikimediaClient.MAX_IDS_PER_REQUEST);

        if (ids.Count == 0)
        {
            return [];
        }

        var props = withLabels ? "labels%7Cclaims&languages=en" : "claims";
        var url = $"{WIKIDATA_API}?action=wbgetentities&format=json&ids={string.Join("%7C", ids)}&props={props}";

        using var doc = await Get(url, token);

        return Read(() => ReadItems(doc.RootElement));
    }

    async Task<JsonDocument> Get(string url, CancellationToken token)
    {
        if (_delay > TimeSpan.Zero)
        {
            await Task.Delay(_delay, token);
        }

        using var response = await _client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var retry = response.Headers.RetryAfter;

            throw new WikimediaRateLimitedException(
                retry?.Delta ?? (retry?.Date is { } date ? date - DateTimeOffset.UtcNow : null)
            );
        }

        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(token);

        JsonDocument doc;

        try
        {
            doc = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        }
        catch (JsonException ex)
        {
            throw new WikimediaResponseException("response was not json", ex);
        }

        // the action api reports its errors in a 200
        if (doc.RootElement.TryGetProperty("error", out var error))
        {
            var message = $"{Text(error, "code")}: {Text(error, "info")}";

            doc.Dispose();

            throw new WikimediaResponseException(message);
        }

        return doc;
    }

    // a response that is not the expected shape surfaces as one of these, from
    // JsonElement's accessors - all mean the same thing to the caller
    static T Read<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new WikimediaResponseException($"unexpected response: {ex.Message}", ex);
        }
    }

    static List<NearbyArticle> ReadNearby(JsonElement root)
    {
        var articles = new List<NearbyArticle>();

        // nothing nearby is answered with no query at all
        if (!root.TryGetProperty("query", out var query) || !query.TryGetProperty("pages", out var pages))
        {
            return articles;
        }

        foreach (var page in pages.EnumerateArray())
        {
            // an article not linked to wikidata, or without coordinates of its
            // own, cannot be placed or classified - so it is not a landmark here
            if (!page.TryGetProperty("pageprops", out var props) ||
                !props.TryGetProperty("wikibase_item", out var item) ||
                !page.TryGetProperty("coordinates", out var coords) ||
                coords.GetArrayLength() == 0)
            {
                continue;
            }

            var id = item.GetString();

            if (id == null || !ItemId().IsMatch(id))
            {
                continue;
            }

            var coord = coords[0];

            articles.Add(new NearbyArticle(
                page.GetProperty("title").GetString()!,
                id,
                Math.Round(coord.GetProperty("lat").GetDecimal(), 6),
                Math.Round(coord.GetProperty("lon").GetDecimal(), 6)
            ));
        }

        return articles;
    }

    static List<WikidataItem> ReadItems(JsonElement root)
    {
        var items = new List<WikidataItem>();

        foreach (var entity in root.GetProperty("entities").EnumerateObject())
        {
            var value = entity.Value;

            if (value.TryGetProperty("missing", out _))
            {
                continue;
            }

            var requested = value.TryGetProperty("redirects", out var redirects)
                ? redirects.GetProperty("from").GetString()!
                : entity.Name;

            var claims = value.TryGetProperty("claims", out var c) ? c : default;

            items.Add(new WikidataItem(
                requested,
                value.TryGetProperty("labels", out var labels) && labels.TryGetProperty("en", out var en)
                    ? en.GetProperty("value").GetString()
                    : null,
                ItemValues(claims, INSTANCE_OF),
                ItemValues(claims, SUBCLASS_OF),
                Earliest(claims, BEGAN),
                Earliest(claims, ENDED)
            ));
        }

        return items;
    }

    // the item ids a property points at.  deprecated statements are ones wikidata
    // keeps only to record that they are wrong, so they are skipped
    static List<string> ItemValues(JsonElement claims, string property) =>
        Statements(claims, property)
            .Select(v => v.TryGetProperty("id", out var id) ? id.GetString() : null)
            .OfType<string>()
            .Where(id => ItemId().IsMatch(id))
            .Distinct()
            .ToList();

    // the earliest date any of the properties records - the earliest of each kind
    // is what media.landmark keeps
    static LandmarkDate? Earliest(JsonElement claims, string[] properties) =>
        properties
            .SelectMany(p => Statements(claims, p))
            .Select(ParseTime)
            .OfType<LandmarkDate>()
            .OrderBy(d => d.Date)
            .FirstOrDefault();

    static IEnumerable<JsonElement> Statements(JsonElement claims, string property)
    {
        if (claims.ValueKind != JsonValueKind.Object || !claims.TryGetProperty(property, out var statements))
        {
            yield break;
        }

        foreach (var statement in statements.EnumerateArray())
        {
            // "somevalue" / "novalue" statements have no datavalue: an unknown
            // date says nothing a filter can use
            if (Text(statement, "rank") != "deprecated" &&
                statement.TryGetProperty("mainsnak", out var snak) &&
                snak.TryGetProperty("datavalue", out var datavalue) &&
                datavalue.TryGetProperty("value", out var value) &&
                value.ValueKind == JsonValueKind.Object)
            {
                yield return value;
            }
        }
    }

    // wikidata's time value as a date and precision.  year- and month-precise
    // dates come with zeros for what is not known, and are stored as the first
    // of the year or month.  dates before year 1 or past 9999 are dropped - they
    // cannot be a postgres DATE, and nothing that old or that far out changes
    // what a photograph from 1977 on shows.  the julian calendar wikidata uses
    // for old dates is ignored for the same reason
    internal static LandmarkDate? ParseTime(JsonElement value)
    {
        if (!value.TryGetProperty("time", out var timeProp) ||
            !value.TryGetProperty("precision", out var precisionProp) ||
            timeProp.GetString() is not { } time)
        {
            return null;
        }

        var match = WikidataTime().Match(time);

        if (!match.Success ||
            match.Groups[1].Value == "-" ||
            !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var year) ||
            year < 1 || year > 9999)
        {
            return null;
        }

        var precision = precisionProp.GetInt16();
        var month = precision >= 10 ? int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture) : 1;
        var day = precision >= 11 ? int.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture) : 1;

        try
        {
            return new LandmarkDate(new LocalDate(year, Math.Max(month, 1), Math.Max(day, 1)), precision);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
