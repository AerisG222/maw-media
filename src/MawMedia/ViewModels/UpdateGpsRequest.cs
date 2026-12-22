namespace MawMedia.ViewModels;

// nullable so a missing coordinate can be told from a zero one: as plain decimals
// an empty body read as 0, 0, and moved the photo to the gulf of guinea
public sealed record UpdateGpsRequest(
    decimal? Latitude,
    decimal? Longitude
)
{
    // what is wrong with it, or null when both values are there and in range
    public string? Validate()
    {
        if (Latitude == null || Longitude == null)
        {
            return "Both latitude and longitude are required.";
        }

        if (Latitude is < -90 or > 90)
        {
            return "Latitude must be between -90 and 90.";
        }

        return Longitude is < -180 or > 180
            ? "Longitude must be between -180 and 180."
            : null;
    }
}
