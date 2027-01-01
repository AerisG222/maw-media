using NodaTime;

namespace MawMedia.Services.Models;

// a row for each file
sealed class SubmissionRecord
{
    public Guid CategoryId { get; set; }
    public required string CategoryName { get; set; }
    public short CategoryYear { get; set; }
    public required string CategorySlug { get; set; }
    public Guid? CategoryOwnerId { get; set; }
    public Guid MediaId { get; set; }
    public required string MediaSlug { get; set; }
    public required string MediaType { get; set; }
    public Guid FileId { get; set; }
    public required string FilePath { get; set; }
    public required string FileType { get; set; }
    public required string FileScale { get; set; }
    public Guid SubmittedBy { get; set; }
    public string? SubmittedByName { get; set; }
    public Instant Created { get; set; }
    public Instant? DeclinedAt { get; set; }
    public string? Reason { get; set; }
    public bool CanDecide { get; set; }
    public bool IsYours { get; set; }
    public Guid? UploadId { get; set; }
    public string? FileName { get; set; }
}

sealed class UnfiledMediaRecord
{
    public Guid MediaId { get; set; }
    public required string MediaSlug { get; set; }
    public required string MediaType { get; set; }
    public Guid FileId { get; set; }
    public required string FilePath { get; set; }
    public required string FileType { get; set; }
    public required string FileScale { get; set; }
    public Instant Created { get; set; }
}
