using MawMedia.Models;

namespace MawMedia.Services.Abstractions;

// landmarks - see docs/landmarks.md.  the first group is the landmark worker's,
// every call admin only (the worker runs as the admin named in its config); the
// next two are the readers', access checked like every other read; the last two
// are the type review, which needs place:edit.
public interface ILandmarkRepository
{
    Task<IReadOnlyList<LandmarkCell>> GetCellsToLookup(Guid userId, int limit, int refreshAfterDays, CancellationToken token = default);
    Task<int> SetCellResult(Guid userId, LandmarkCell cell, IReadOnlyList<LandmarkFound> landmarks, CancellationToken token = default);
    Task<int> SetCellFailure(Guid userId, LandmarkCell cell, string error, CancellationToken token = default);
    Task<IReadOnlyList<string>> GetClassesToFetch(Guid userId, int limit, CancellationToken token = default);
    Task<int> SetClasses(Guid userId, IReadOnlyList<LandmarkClassFound> classes, CancellationToken token = default);

    Task<IReadOnlyList<MediaLandmark>> GetMediaLandmarks(Guid userId, Guid mediaId, CancellationToken token = default);
    Task<string?> GetLandmarkTitle(Guid userId, string landmarkId, CancellationToken token = default);

    Task<IReadOnlyList<LandmarkType>> GetLandmarkTypes(Guid userId, CancellationToken token = default);
    // 0 = done, 1 = without place:edit, 2 = no such type
    Task<int> SetLandmarkTypeHidden(Guid userId, string typeId, bool? hidden, CancellationToken token = default);
}
