using NodaTime;

namespace MawMedia.Models;

// how the work on uploaded files is going, for an admin - see media.get_processing_status for what each
// of it is.  a stage is a number here: tables/media.processing_task.sql
public sealed record ProcessingStatus(
    IReadOnlyList<ProcessingStageStatus> Stages,
    IReadOnlyList<ProcessorStatus> Processors,
    IReadOnlyList<ProcessingFailureDetail> Failures,
    ArchiveStatus Archive
);

public sealed record ProcessingStageStatus(
    int Stage,
    long Waiting,
    long Retrying,
    long Claimed,
    long Failed,
    Instant? Oldest
);

public sealed record ProcessorStatus(
    string Name,
    IReadOnlyList<int> Stages,
    bool IsCurrent,
    bool IsSilent,
    Instant LastSeen,
    IReadOnlyList<int> WorkingOn
);

// UserName and what follows from the upload are null for a photo of the library, which was never one
public sealed record ProcessingFailureDetail(
    Guid Id,
    int Stage,
    string? FileName,
    long? FileSize,
    string? UserName,
    Guid? MediaId,
    string? CategoryName,
    short? CategoryYear,
    string? CategorySlug,
    string? Error,
    string? ClaimedBy,
    Instant? Finished
);

// second copies of what people uploaded, outside the server
public sealed record ArchiveStatus(
    long Waiting,
    long Bytes,
    long Failed,
    string? Error,
    Instant? Oldest,
    bool IsLate,
    long Archived,
    Instant? LastArchived
);
