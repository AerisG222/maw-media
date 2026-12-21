using System.Globalization;
using System.Net.Http.Json;
using Microsoft.Extensions.Options;

namespace MawMedia.ReverseGeocodeWorker;

// google's reverse geocode api: the address, and the points of interest, at a
// latitude / longitude.  ported from the ReverseGeocode tool, which this job
// replaces.
//
// google answers 200 even when the lookup did not succeed - the outcome is in
// the payload's status, which the caller checks.  a failed request (network, a
// non-2xx, no body) throws.  no resilience handler: every retry is a lookup
// counted against the free tier
internal sealed class GoogleGeocodeClient
    : IGoogleGeocodeClient
{
    const string GEOCODE_API = "https://maps.googleapis.com/maps/api/geocode/json";

    readonly HttpClient _client;
    readonly string _apiKey;

    public GoogleGeocodeClient(HttpClient client, IOptions<ReverseGeocodeConfig> config)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(config);

        _client = client;
        _apiKey = config.Value.GoogleApiKey;
    }

    public async Task<ReverseGeocodeResult> ReverseGeocode(
        decimal latitude,
        decimal longitude,
        CancellationToken token = default
    )
    {
        // google expects a '.' decimal separator - the current culture could give ','
        var latlng = string.Create(CultureInfo.InvariantCulture, $"{latitude},{longitude}");
        var url = $"{GEOCODE_API}?latlng={Uri.EscapeDataString(latlng)}&key={Uri.EscapeDataString(_apiKey)}";

        var response = await _client.GetFromJsonAsync<ReverseGeocodeResponse>(url, token)
            ?? throw new HttpRequestException("Reverse geocode request succeeded but returned no content.");

        return BuildResult(response, MetadataAdapter.RelevantTypes);
    }

    internal static ReverseGeocodeResult BuildResult(ReverseGeocodeResponse response, IReadOnlySet<string> typesOfInterest)
    {
        var result = new ReverseGeocodeResult
        {
            Status = response.status
        };

        if (string.Equals(response.status, "OK", StringComparison.OrdinalIgnoreCase))
        {
            // order components from most detailed to least
            var addressComponents = (response.results ?? [])
                .OrderByDescending(results => results.address_components?.Count ?? 0)
                .ToList();

            result.FormattedAddress = addressComponents.FirstOrDefault()?.formatted_address;

            var components = addressComponents.SelectMany(result => result.address_components ?? []);

            // google repeats the same component across results, so track the pois we have already
            // captured - unlike Details, the list cannot dedupe them on its own.
            var seenPointsOfInterest = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var component in components)
            {
                if (component.long_name is null || component.types is null)
                {
                    continue;
                }

                var value = new ReverseGeocodeValue(component.long_name, component.short_name, component.types);

                // index under each individual type rather than the joined tuple, so lookups do not
                // depend on the order google happened to return `types` in.
                foreach (var type in component.types)
                {
                    if (typesOfInterest.Contains(type))
                    {
                        result.Details.TryAdd(type, value);
                    }
                }

                if (value.IsPointOfInterest && seenPointsOfInterest.Add(BuildKey(component)))
                {
                    result.PointsOfInterest.Add(value);
                }
            }
        }

        return result;
    }

    static string BuildKey(AddressComponent ac) =>
        $"{ac.long_name}|{string.Join(":", ac.types ?? [])}";
}
