using MawMedia.Models;

namespace MawMedia.Services.Abstractions;

// the landmark worker's view of the database.  every call is admin only, and the
// worker runs as the admin named in its config.  see docs/landmarks.md
public interface ILandmarkRepository
{
    Task<IReadOnlyList<LandmarkCell>> GetCellsToLookup(Guid userId, int limit, int refreshAfterDays, CancellationToken token = default);
    Task<int> SetCellResult(Guid userId, LandmarkCell cell, IReadOnlyList<LandmarkFound> landmarks, CancellationToken token = default);
    Task<int> SetCellFailure(Guid userId, LandmarkCell cell, string error, CancellationToken token = default);
    Task<IReadOnlyList<string>> GetClassesToFetch(Guid userId, int limit, CancellationToken token = default);
    Task<int> SetClasses(Guid userId, IReadOnlyList<LandmarkClassFound> classes, CancellationToken token = default);
}
