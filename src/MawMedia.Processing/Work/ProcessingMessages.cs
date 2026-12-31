using System.Text.Json;

namespace MawMedia.Processing.Work;

// what a program that processes files and the api say to each other: see docs/content-management.md,
// section 5.2

// asks for a task of one of these stages.  Processor is the name it goes by, for admins to see.
// SettingsVersion is ScalePlan.SETTINGS_VERSION as it was built with
public sealed record ProcessingRequest(
    string Processor,
    IReadOnlyList<ProcessingStage> Stages,
    int SettingsVersion
);

// a task it was given.  Id is of the claim, which is all it needs from here on, and which is worth
// nothing once LeaseSeconds have passed without it being renewed.  MediaType is null in the first
// stage, which finds that out
public sealed record ProcessingClaim(
    Guid Id,
    ProcessingStage Stage,
    MediaType? MediaType,
    long SourceBytes,
    int LeaseSeconds
);

// what it made, once every file has been sent.  Width and Height are of the source as it is displayed.
// Metadata is all exiftool said, and only wanted of the first stage
public sealed record ProcessingResult(
    MediaType MediaType,
    int Width,
    int Height,
    float? Duration,
    JsonElement? Metadata,
    IReadOnlyList<ProcessedFile> Files
);

public sealed record ProcessedFile(
    string Scale,
    bool IsPoster,
    int Width,
    int Height,
    long Bytes
);

// Refuse: it is nothing that can be shown, and trying again is no use.  only the first stage says so
public sealed record ProcessingFailure(
    string Error,
    bool Refuse = false
);

// how much of a file the api has.  the next chunk goes there
public sealed record ProcessedFileProgress(
    long ReceivedBytes
);
