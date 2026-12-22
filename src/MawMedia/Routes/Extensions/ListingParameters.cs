namespace MawMedia.Routes.Extensions;

// the ?o= and ?t= every paged listing takes.  checked rather than passed along:
// the repositories throw on a negative offset, which would answer a caller's
// mistake with a 500, and a mistyped media type would be an empty page that looks
// like there is nothing there.
public static class ListingParameters
{
    // what is wrong with them, or null when nothing is
    public static string? Validate(int offset, string? mediaType)
    {
        if (mediaType is not (null or "photo" or "video"))
        {
            return "Media type must be photo or video.";
        }

        return offset < 0
            ? "Offset must be greater than or equal to 0."
            : null;
    }
}
