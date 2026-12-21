namespace MawMedia.Models;

// a landmark near where a media was taken.  Id is the wikidata item, which is
// also what the summary route takes.  BearingDegrees is from the media to the
// landmark, clockwise from true north
public sealed record MediaLandmark(
    string Id,
    string Title,
    double DistanceMeters,
    double BearingDegrees
);
