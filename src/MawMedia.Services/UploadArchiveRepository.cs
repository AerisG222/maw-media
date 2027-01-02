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

    public Task<bool> SetArchived(Guid mediaId, string key, CancellationToken token = default) =>
        ExecuteScalarInTransaction<bool>("SELECT media.set_media_archived(@mediaId, @key, NULL);", new { mediaId, key }, token);

    public Task<bool> SetFailed(Guid mediaId, string error, CancellationToken token = default) =>
        ExecuteScalarInTransaction<bool>("SELECT media.set_media_archived(@mediaId, NULL, @error);", new { mediaId, error }, token);
}
