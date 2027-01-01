using MawMedia.Models;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MawMedia.Services;

public sealed class UploadArchiveRepository
    : BaseRepository, IUploadArchiveRepository
{
    public UploadArchiveRepository(
        ILogger<UploadArchiveRepository> log,
        NpgsqlConnection conn
    ) : base(log, conn)
    {

    }

    public async Task<IReadOnlyList<UploadToArchive>> GetWaiting(CancellationToken token = default) =>
        (await Query<UploadToArchive>("SELECT * FROM media.get_uploads_to_archive();", null, token)).ToList();

    public Task<bool> SetArchived(Guid uploadId, CancellationToken token = default) =>
        ExecuteScalarInTransaction<bool>("SELECT media.set_upload_archived(@uploadId);", new { uploadId }, token);

    public Task<bool> SetFailed(Guid uploadId, string error, CancellationToken token = default) =>
        ExecuteScalarInTransaction<bool>("SELECT media.set_upload_archived(@uploadId, @error);", new { uploadId, error }, token);
}
