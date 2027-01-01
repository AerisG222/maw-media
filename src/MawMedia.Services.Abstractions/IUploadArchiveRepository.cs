using MawMedia.Models;

namespace MawMedia.Services.Abstractions;

// which uploaded files are to have a second copy, for the job that makes them
public interface IUploadArchiveRepository
{
    Task<IReadOnlyList<UploadToArchive>> GetWaiting(CancellationToken token = default);
    Task<bool> SetArchived(Guid uploadId, CancellationToken token = default);
    Task<bool> SetFailed(Guid uploadId, string error, CancellationToken token = default);
}
