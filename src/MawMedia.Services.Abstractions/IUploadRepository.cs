using MawMedia.Models;
using NodaTime;

namespace MawMedia.Services.Abstractions;

// files people send to a category, in chunks: see docs/content-management.md, section 5.1.
//
// IUploadService is what came before this, and stays until the android app has moved
public interface IUploadRepository
{
    Task<UploadOverview> GetOverview(Guid userId, CancellationToken token = default);

    // what to do with files that are about to be sent, one answer for each
    Task<IReadOnlyList<UploadMatch>> Find(Guid userId, Guid categoryId, IReadOnlyList<UploadCandidate> files, CancellationToken token = default);

    // the upload is there only when the outcome is Applied
    Task<(AccessOutcome Outcome, Upload? Upload)> Create(Guid userId, Guid categoryId, string fileName, long fileSize, Instant? fileModified, CancellationToken token = default);

    // one that is being sent has how much of it is really here, for carrying on
    Task<Upload?> Get(Guid userId, Guid uploadId, CancellationToken token = default);

    // adds what comes next to a file.  offset is where the sender thinks that is.  always comes with
    // how much there is, unless there is no such upload
    Task<(AppendOutcome Outcome, UploadProgress? Progress)> Append(Guid userId, Guid uploadId, long offset, long length, Stream content, CancellationToken token = default);

    // the same file in another category, without sending it again
    Task<(AccessOutcome Outcome, Upload? Upload)> Copy(Guid userId, Guid uploadId, Guid categoryId, CancellationToken token = default);

    // false when it is not theirs, or is a photo by now
    Task<bool> Delete(Guid userId, Guid uploadId, CancellationToken token = default);

    // where the file is and what it was called, for whoever sent it and admins
    Task<(string Path, string FileName)?> GetOriginal(Guid userId, Guid uploadId, CancellationToken token = default);

    // whether the disk can take this much more
    bool HasRoomFor(long bytes);
}

public enum AppendOutcome
{
    Added,
    NotFound,

    // it does not follow what is here, or something else is being added right now
    OutOfPlace,

    // more than the file was said to have
    TooMuch
}
