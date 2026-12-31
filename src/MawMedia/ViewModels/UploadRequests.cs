using MawMedia.Models;
using NodaTime;

namespace MawMedia.ViewModels;

public sealed record FindUploadsRequest(
    Guid CategoryId,
    UploadCandidate[]? Files
);

public sealed record CreateUploadRequest(
    Guid CategoryId,
    string? FileName,
    long FileSize,
    Instant? FileModified
);

public sealed record CopyUploadRequest(
    Guid CategoryId
);
