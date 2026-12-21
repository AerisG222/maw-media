namespace MawMedia.ReverseGeocodeWorker;

internal sealed class ReverseGeocodeResult
{
    public string? Status { get; set; }
    public string? FormattedAddress { get; set; }

    // keyed by a single google address component type ("locality", "postal_code", ...), most
    // specific result winning.  google does not guarantee the order of a component's `types`
    // array, so keying on the joined tuple would force callers to guess every permutation.
    public Dictionary<string, ReverseGeocodeValue> Details { get; } = [];

    // kept out of Details: distinct points of interest all share the "point_of_interest" type,
    // so a single dictionary slot could not hold them all.
    public List<ReverseGeocodeValue> PointsOfInterest { get; } = [];
}

internal sealed class ReverseGeocodeValue
{
    // google tags every point of interest with these generic markers, alongside zero or more
    // specific types (transit_station, tourist_attraction, ...) saying what the place actually is.
    const string POINT_OF_INTEREST = "point_of_interest";
    const string ESTABLISHMENT = "establishment";

    public string LongName { get; }
    public string? ShortName { get; }
    public IReadOnlyList<string> Types { get; }

    public bool IsPointOfInterest =>
        Types.Contains(POINT_OF_INTEREST);

    // the useful label for a poi is whatever type google returns beyond the generic markers
    public string? SpecificType =>
        Types.FirstOrDefault(type => type is not POINT_OF_INTEREST and not ESTABLISHMENT);

    public ReverseGeocodeValue(string longName, string? shortName, IReadOnlyList<string> types)
    {
        LongName = longName;
        ShortName = shortName;
        Types = types;
    }
}
