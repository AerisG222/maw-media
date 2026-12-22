using NodaTime;

namespace MawMedia.Models;

// the state of the data, for an admin - see media.get_admin_summary for what each
// figure counts.  sizes are in bytes and durations in seconds
public sealed record AdminSummary(
    LibrarySummary Library,
    FileSummary Files,
    LocationSummary Locations,
    LandmarkDataSummary Landmarks,
    LandmarkAreaSummary LandmarkAreas,
    PeopleSummary People,
    ActivitySummary Activity,
    DatabaseSummary Database
);

public sealed record LibrarySummary(
    long Categories,
    long Media,
    long MediaWithoutCategory,
    long MediaWithoutLocation,
    long MediaWithLocationOverride,
    IReadOnlyList<LibraryTypeSummary> Types
);

public sealed record LibraryTypeSummary(string Type, long Media, double Duration);

public sealed record FileSummary(long Files, long Bytes, IReadOnlyList<ScaleSummary> Scales);

public sealed record ScaleSummary(string Scale, long Files, long Bytes);

public sealed record LocationSummary(
    long Total,
    long Unused,
    long AwaitingGeocode,
    long GeocodedWithoutPlace,
    long MediaAwaitingCorrection,
    long Places,
    long PointsOfInterest,
    Instant? LastGeocoded
);

// not LandmarkSummary, which is a landmark's wikipedia overview
public sealed record LandmarkDataSummary(
    long Total,
    long Shown,
    long Types,
    long TypesAwaitingFetch,
    Instant? LastLookedUp
);

public sealed record LandmarkAreaSummary(
    long Total,
    long LookedUp,
    long Failed,
    long NeverTried,
    long DueNow,
    long MediaWaiting
);

public sealed record PeopleSummary(
    long Named,
    long Unnamed,
    long SetAside,
    long Faces,
    long FacesUnassigned
);

// favorites are counted per user: one category two people like is two
public sealed record ActivitySummary(
    long Users,
    long Comments,
    long FavoriteMedia,
    long FavoriteCategories
);

public sealed record DatabaseSummary(long Bytes, IReadOnlyList<TableSummary> Tables);

// Rows is an estimate, null for a table postgres has not analyzed yet
public sealed record TableSummary(string Name, long Bytes, long? Rows);
