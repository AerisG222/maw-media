namespace MawMedia.Models;

// a category where an override stands in for locations the files recorded, and how
// far it moved them - see media.get_gps_override_review for what each count means
public sealed record GpsOverrideReview(
    Guid CategoryId,
    string CategoryName,
    short CategoryYear,
    string CategorySlug,
    int MediaCount,
    int WithRecorded,
    int Overridden,
    int MovedFar,
    int SpotsBefore,
    int SpotsAfter,
    double MedianMeters,
    double MaxMeters
);
