using NodaTime;

namespace MawMedia.Models;

// a file somebody sent, or is sending.  see tables/media.upload.sql for what each status means,
// and funcs/media.get_uploads.sql for Processing
public sealed record Upload(
    Guid Id,
    Guid CategoryId,
    string CategoryName,
    string Status,
    string? Reason,
    string FileName,
    long FileSize,
    Instant? FileModified,
    long ReceivedBytes,
    Instant Created,
    string? Processing
);

// what somebody has uploaded, and what they still may.  AllowedBytes is null for those who are held
// back only by the disk
public sealed record UploadOverview(
    long UsedBytes,
    long? AllowedBytes,
    long MaxFileBytes,
    int ChunkBytes,
    IReadOnlyList<string> Extensions,
    IReadOnlyList<Upload> Uploads
);

// a file somebody is about to send.  Sha256 in hex, where it was quick to work out
public sealed record UploadCandidate(
    string Name,
    long Size,
    Instant? Modified,
    string? Sha256
);

// what to do with it: see funcs/media.find_uploads.sql
public sealed record UploadMatch(
    int FileIndex,
    string Answer,
    Guid? UploadId,
    Guid? CategoryId,
    string? CategoryName,
    Guid? MediaId,
    bool CanMove
);

// Status as it is after a chunk: 'checking' once that was the last one
public sealed record UploadProgress(
    long ReceivedBytes,
    string Status
);
