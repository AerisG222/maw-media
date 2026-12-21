namespace MawMedia.Models;

// one landmark from a cell lookup, as media.set_landmark_cell_result records it
public sealed record LandmarkFound(
    string WikidataId,
    string Title,
    decimal Latitude,
    decimal Longitude,
    LandmarkDate? Began,
    LandmarkDate? Ended,
    IReadOnlyList<string> Classes
);
