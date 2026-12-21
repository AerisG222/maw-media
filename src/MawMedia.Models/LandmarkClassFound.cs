namespace MawMedia.Models;

// what wikidata says about a landmark class, as media.set_landmark_classes
// records it: its english label (null when it has none) and its direct parents
public sealed record LandmarkClassFound(
    string WikidataId,
    string? Label,
    IReadOnlyList<string> Parents
);
