namespace MawMedia.Models;

// a coordinate rounded to three places - the unit the landmark worker looks up.
// see docs/landmarks.md, "Cells, not locations"
public sealed record LandmarkCell(
    decimal Latitude,
    decimal Longitude
);
