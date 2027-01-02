using MawMedia.Models;

namespace MawMedia.Services.Abstractions;

// which uploaded files are to have a second copy, for the job that makes them
public interface IUploadArchiveRepository
{
    Task<IReadOnlyList<UploadToArchive>> GetWaiting(CancellationToken token = default);
    // key is what it is called in the bucket
    Task<bool> SetArchived(Guid mediaId, string key, CancellationToken token = default);
    Task<bool> SetFailed(Guid mediaId, string error, CancellationToken token = default);
}
