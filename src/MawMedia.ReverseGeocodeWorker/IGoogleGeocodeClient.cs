namespace MawMedia.ReverseGeocodeWorker;

internal interface IGoogleGeocodeClient
{
    Task<ReverseGeocodeResult> ReverseGeocode(decimal latitude, decimal longitude, CancellationToken token = default);
}
