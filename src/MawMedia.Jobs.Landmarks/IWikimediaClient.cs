using MawMedia.Models;

namespace MawMedia.Jobs.Landmarks;

internal interface IWikimediaClient
{
    // wbgetentities takes at most this many ids per request
    const int MAX_IDS_PER_REQUEST = 50;

    // english wikipedia articles with coordinates near the cell's centre - one request
    Task<IReadOnlyList<NearbyArticle>> SearchNearby(LandmarkCell cell, int radiusInMeters, CancellationToken token = default);

    // wikidata items, at most MAX_IDS_PER_REQUEST - one request.  ids wikidata
    // does not have are left out
    Task<IReadOnlyList<WikidataItem>> GetItems(IReadOnlyCollection<string> ids, bool withLabels, CancellationToken token = default);
}

internal sealed record NearbyArticle(
    string Title,
    string WikidataId,
    decimal Latitude,
    decimal Longitude
);

// RequestedId is the id that was asked for: wikidata answers a merged item with
// the item it was merged into, under that item's id
internal sealed record WikidataItem(
    string RequestedId,
    string? Label,
    IReadOnlyList<string> InstanceOf,
    IReadOnlyList<string> SubclassOf,
    LandmarkDate? Began,
    LandmarkDate? Ended
);
