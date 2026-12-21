namespace MawMedia.Models;

// a landmark class as the admin type review sees it - see
// media.get_landmark_classes for what each flag means.  Label is null when
// wikidata has no english label, or the class has not been fetched yet
public sealed record LandmarkType(
    string Id,
    string? Label,
    int LandmarkCount,
    bool Hidden,
    bool HiddenByRule,
    bool? HiddenOverride,
    bool Gone
);
