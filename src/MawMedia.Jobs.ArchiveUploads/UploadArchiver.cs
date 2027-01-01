using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using MawMedia.Models;
using MawMedia.Services;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NodaTime;
using NodaTime.Serialization.SystemTextJson;

namespace MawMedia.Jobs.ArchiveUploads;

public interface IUploadArchiver
{
    Task<ArchivePass> RunAsync(CancellationToken token = default);
}

// what one pass did, for the log and for tests
public sealed record ArchivePass(
    int Waiting,
    int Archived,
    long Bytes,
    int Failed,
    string? StoppedBecause
);

// one pass of making second copies of what people uploaded, once it is published: see
// docs/content-management.md, section 5.3, and views/media.upload_to_archive.sql for which those are.
//
//   {prefix}/{user id}/{year}/{date}/{upload id}/{name it came with}
//   {prefix}/{user id}/{year}/{date}/{upload id}/upload.json              who, when and where
//
// as on the server, but for the name.  one at a time, and each is noted as soon as it is there, so a pass that
// is stopped loses nothing but the one it was at.
//
//   - a file that is gone, or is no longer what was uploaded, is a failure of its own, and the others go on.  a
//     broken file is not to be kept as if it were the original;
//   - when aws does not take one, it would hardly take the next, so the pass ends.  what failed goes last in the
//     next one, so a single file it will not take does not hold up the rest
internal sealed class UploadArchiver
    : IUploadArchiver
{
    // no upload is called this, as it is neither a photo nor a video
    internal const string DETAILS = "upload.json";

    const int BUFFER_BYTES = 128 * 1024;

    // for people to read: names as they are, rather than escaped
    static readonly JsonSerializerOptions _json = new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    }.ConfigureForNodaTime(DateTimeZoneProviders.Tzdb);

    readonly ILogger<UploadArchiver> _log;
    readonly IUploadArchiveRepository _repository;
    readonly UploadStore _uploads;
    readonly IArchiveStore _archive;
    readonly string _prefix;

    public UploadArchiver(
        ILogger<UploadArchiver> log,
        IUploadArchiveRepository repository,
        UploadStore uploads,
        IArchiveStore archive,
        IOptions<ArchiveConfig> config
    )
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(uploads);
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(config);

        _log = log;
        _repository = repository;
        _uploads = uploads;
        _archive = archive;
        _prefix = config.Value.Prefix.Trim('/');
    }

    public async Task<ArchivePass> RunAsync(CancellationToken token = default)
    {
        var uploads = await _repository.GetWaiting(token);

        int archived = 0, failed = 0;
        long bytes = 0;
        string? stoppedBecause = null;

        foreach (var upload in uploads)
        {
            token.ThrowIfCancellationRequested();

            if (await FindProblem(upload, token) is { } problem)
            {
                _log.LogError("Upload {Upload} can not be archived: {Problem}", upload.Id, problem);
                await _repository.SetFailed(upload.Id, problem, token);
                failed++;
                continue;
            }

            try
            {
                await Archive(upload, token);
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                _log.LogError(ex, "Upload {Upload} was not archived.", upload.Id);
                await _repository.SetFailed(upload.Id, ex.Message, token);
                failed++;
                stoppedBecause = ex.Message;
                break;
            }

            // it is there, so this is said even when asked to stop
            await _repository.SetArchived(upload.Id, CancellationToken.None);
            archived++;
            bytes += upload.FileSize;
        }

        return new ArchivePass(uploads.Count, archived, bytes, failed, stoppedBecause);
    }

    async Task<string?> FindProblem(UploadToArchive upload, CancellationToken token)
    {
        if (_uploads.GetOriginalPath(upload.UserId, upload.Id) is not { } path)
        {
            return "The file is not on the server any more.";
        }

        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BUFFER_BYTES, FileOptions.Asynchronous | FileOptions.SequentialScan);

            return (await SHA256.HashDataAsync(stream, token)).AsSpan().SequenceEqual(upload.Sha256)
                ? null
                : "The file is not what was uploaded any more.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"The file can not be read: {ex.Message}";
        }
    }

    async Task Archive(UploadToArchive upload, CancellationToken token)
    {
        var folder = $"{_prefix}/{upload.UserId}/{DateFolder.For(upload.Id)}/{upload.Id}";
        var file = new FileInfo(_uploads.GetOriginalPath(upload.UserId, upload.Id)!);

        await _archive.Add($"{folder}/{upload.FileName}", file, upload.Sha256, token);

        await _archive.Add($"{folder}/{DETAILS}", JsonSerializer.SerializeToUtf8Bytes(new
        {
            upload.FileName,
            upload.FileSize,
            upload.FileModified,
            Sha256 = Convert.ToHexStringLower(upload.Sha256),
            Uploaded = upload.Created,
            UploadedBy = new { Id = upload.UserId, Name = upload.UserName },
            // when it was archived.  it may have been moved since
            Category = new { Id = upload.CategoryId, Name = upload.CategoryName, Year = upload.CategoryYear },
            upload.MediaId
        }, _json), token);
    }
}
