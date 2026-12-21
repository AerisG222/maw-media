namespace MawMedia.ReverseGeocodeWorker;

// these mirror the raw google payload, so every member is nullable - google omits fields freely,
// and we would rather normalize at the boundary (see GoogleGeocodeClient.BuildResult) than trust it.
// only what is read is kept
internal sealed class ReverseGeocodeResponse
{
#pragma warning disable IDE1006 // google's names, so System.Text.Json binds them as they are
    public List<Result>? results { get; set; }
    public string? status { get; set; }
#pragma warning restore IDE1006
}

internal sealed class Result
{
#pragma warning disable IDE1006
    public List<AddressComponent>? address_components { get; set; }
    public string? formatted_address { get; set; }
#pragma warning restore IDE1006
}

internal sealed class AddressComponent
{
#pragma warning disable IDE1006
    public string? long_name { get; set; }
    public string? short_name { get; set; }
    public List<string>? types { get; set; }
#pragma warning restore IDE1006
}
