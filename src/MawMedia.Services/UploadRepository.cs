using System.Text.Json;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using MawMedia.Services.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NodaTime;
using NodaTime.Serialization.SystemTextJson;
using Npgsql;

namespace MawMedia.Services;

public sealed class UploadRepository
    : BaseRepository, IUploadRepository
{
    // a dropped connection costs one of these.  the gateway lets through a little more
    // (maw-gateway, the location for /uploads/)
    public const int CHUNK_BYTES = 8 * 1024 * 1024;

    static readonly JsonSerializerOptions CandidateJson =
        new JsonSerializerOptions(JsonSerializerDefaults.Web)
            .ConfigureForNodaTime(DateTimeZoneProviders.Tzdb);

    readonly UploadStore _store;
    readonly IUploadChecker _checker;
    readonly UploadConfig _config;

    public UploadRepository(
        ILogger<UploadRepository> log,
        NpgsqlConnection conn,
        UploadStore store,
        IUploadChecker checker,
        IOptions<UploadConfig> config
    ) : base(log, conn)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(checker);
        ArgumentNullException.ThrowIfNull(config);

        _store = store;
        _checker = checker;
        _config = config.Value;
    }

    public bool HasRoomFor(long bytes) => _store.HasRoomFor(bytes);

    public async Task<UploadOverview> GetOverview(Guid userId, CancellationToken token = default)
    {
        var allowance = await QuerySingle<UploadAllowanceRecord>(
            "SELECT * FROM media.get_upload_allowance(@userId, @allowance);",
            new { userId, allowance = _config.AllowanceBytes },
            token);
        var uploads = await Query<UploadRecord>("SELECT * FROM media.get_uploads(@userId);", new { userId }, token);

        return new UploadOverview(
            allowance!.UsedBytes,
            allowance.AllowedBytes,
            _config.MaxFileBytes,
            CHUNK_BYTES,
            UploadName.Extensions,
            [.. uploads.Select(Build)]
        );
    }

    public async Task<IReadOnlyList<UploadMatch>> Find(Guid userId, Guid categoryId, IReadOnlyList<UploadCandidate> files, CancellationToken token = default) =>
        (await Query<UploadMatch>(
            "SELECT * FROM media.find_uploads(@userId, @categoryId, @files::JSONB);",
            new { userId, categoryId, files = JsonSerializer.Serialize(files, CandidateJson) },
            token)).ToList();

    public async Task<(AccessOutcome Outcome, Upload? Upload)> Create(Guid userId, Guid categoryId, string fileName, long fileSize, Instant? fileModified, CancellationToken token = default)
    {
        var uploadId = Guid.CreateVersion7();
        var outcome = await CreateRow(userId, uploadId, categoryId, fileName, fileSize, fileModified, token);

        if (outcome != AccessOutcome.Applied)
        {
            return (outcome, null);
        }

        try
        {
            _store.Create(userId, uploadId);
        }
        catch
        {
            await Delete(userId, uploadId, CancellationToken.None);
            throw;
        }

        return (outcome, await Get(userId, uploadId, token));
    }

    public async Task<Upload?> Get(Guid userId, Guid uploadId, CancellationToken token = default)
    {
        var record = await GetRecord(userId, uploadId, token);

        if (record == null)
        {
            return null;
        }

        var upload = Build(record);

        return upload.Status == UploadStatus.Uploading
            ? upload with { ReceivedBytes = _store.GetReceivedBytes(record.UserId, uploadId) }
            : upload;
    }

    public async Task<(AppendOutcome Outcome, UploadProgress? Progress)> Append(Guid userId, Guid uploadId, long offset, long length, Stream content, CancellationToken token = default)
    {
        var record = await GetRecord(userId, uploadId, token);

        // an admin sees anybody's, but adds only to their own
        if (record == null || record.UserId != userId)
        {
            return (AppendOutcome.NotFound, null);
        }

        // the last chunk was sent again, as the answer to it was lost
        if (record.Status != UploadStatus.Uploading)
        {
            return (AppendOutcome.OutOfPlace, new UploadProgress(record.ReceivedBytes, record.Status));
        }

        var (outcome, received) = await _store.Append(userId, uploadId, offset, length, record.FileSize, content, token);

        // also when nothing was added, as all of it may be here without that having been noted: the
        // api could have stopped in between
        if (outcome == AppendOutcome.NotFound)
        {
            return (outcome, null);
        }

        var status = await ExecuteScalarInTransaction<string?>(
            "SELECT media.set_upload_progress(@userId, @uploadId, @received);",
            new { userId, uploadId, received },
            CancellationToken.None);

        if (status == UploadStatus.Checking)
        {
            _checker.Request();
        }

        // thrown away meanwhile
        return status == null
            ? (AppendOutcome.NotFound, null)
            : (outcome, new UploadProgress(received, status));
    }

    public async Task<(AccessOutcome Outcome, Upload? Upload)> Copy(Guid userId, Guid uploadId, Guid categoryId, CancellationToken token = default)
    {
        var from = await GetRecord(userId, uploadId, token);

        if (from == null || from.UserId != userId || from.Status != UploadStatus.Received)
        {
            return (AccessOutcome.NotFound, null);
        }

        var copyId = Guid.CreateVersion7();
        var outcome = await CreateRow(userId, copyId, categoryId, from.FileName, from.FileSize, from.FileModified, token);

        if (outcome != AccessOutcome.Applied)
        {
            return (outcome, null);
        }

        // from here on it is like any other that has just arrived, which also sees to there being
        // one in that category already
        if (!_store.Link(userId, uploadId, copyId))
        {
            _log.LogError("Unable to copy upload {UPLOAD}", uploadId);

            await Delete(userId, copyId, CancellationToken.None);

            return (AccessOutcome.NotFound, null);
        }

        await ExecuteScalarInTransaction<string?>(
            "SELECT media.set_upload_progress(@userId, @copyId, @size);",
            new { userId, copyId, size = from.FileSize },
            CancellationToken.None);

        _checker.Request();

        return (outcome, await Get(userId, copyId, token));
    }

    public async Task<bool> Delete(Guid userId, Guid uploadId, CancellationToken token = default)
    {
        if (!await ExecuteScalarInTransaction<bool>("SELECT media.delete_upload(@userId, @uploadId);", new { userId, uploadId }, token))
        {
            return false;
        }

        _store.Delete(userId, uploadId);

        return true;
    }

    public async Task<(string Path, string FileName)?> GetOriginal(Guid userId, Guid uploadId, CancellationToken token = default)
    {
        var record = await GetRecord(userId, uploadId, token);

        return record?.Status == UploadStatus.Received && _store.GetOriginalPath(record.UserId, uploadId) is { } path
            ? (path, record.FileName)
            : null;
    }

    async Task<UploadRecord?> GetRecord(Guid userId, Guid uploadId, CancellationToken token) =>
        await QuerySingle<UploadRecord>("SELECT * FROM media.get_uploads(@userId, @uploadId);", new { userId, uploadId }, token);

    async Task<AccessOutcome> CreateRow(Guid userId, Guid uploadId, Guid categoryId, string fileName, long fileSize, Instant? fileModified, CancellationToken token)
    {
        var outcome = (AccessOutcome)await ExecuteScalarInTransaction<int>(
            "SELECT media.create_upload(@userId, @uploadId, @categoryId, @fileName, @fileSize, @fileModified, @allowance);",
            new { userId, uploadId, categoryId, fileName, fileSize, fileModified, allowance = _config.AllowanceBytes },
            token);

        if (outcome != AccessOutcome.Applied)
        {
            _log.LogWarning("Refused an upload to category {CATEGORY}: {OUTCOME}", categoryId, outcome);
        }

        return outcome;
    }

    static Upload Build(UploadRecord r) =>
        new(r.Id, r.CategoryId, r.CategoryName, r.Status, r.Reason, r.FileName, r.FileSize, r.FileModified, r.ReceivedBytes, r.Created, r.Processing);
}
