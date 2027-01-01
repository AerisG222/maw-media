using NodaTime;

namespace MawMedia.Models;

// a photo added to a category that is not in it: it waits to be approved, or was declined
public sealed record Submission(
    Media Media,
    string CategoryName,

    // null for the library's
    Guid? CategoryOwnerId,
    Guid SubmittedBy,
    string? SubmittedByName,
    Instant Created,

    // null while it waits
    Instant? DeclinedAt,
    string? Reason,

    // to approve or decline
    bool CanDecide,

    // to withdraw
    bool IsYours,

    // the original, when there is one that the caller may download
    OriginalFile? Original
);

// as it was sent, and under the name it had.  FileName is for a program that can not read the one that
// comes with the file
public sealed record OriginalFile(
    Guid UploadId,
    string FileName
);

// what the caller may do in one category, and what is waiting there as far as they may know
public sealed record CategorySubmissions(
    bool CanAdd,

    // what they add waits for somebody else to approve it
    bool NeedsApproval,
    bool CanDecide,
    IReadOnlyList<Submission> Submissions
);

// a photo of the caller's that is in no category
public sealed record UnfiledMedia(
    Guid Id,
    string Slug,
    string Type,
    Instant Created,
    IReadOnlyList<MediaFile> Files
);
