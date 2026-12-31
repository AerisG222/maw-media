using NodaTime;

namespace MawMedia.Services.Models;

// what media.get_processing_claim says.  those of the upload are null for the library's, which never
// was one
sealed class ProcessingClaimRecord
{
    public short Stage { get; init; }
    public Guid? UploadId { get; init; }
    public Guid? UploadedBy { get; init; }
    public string? FileName { get; init; }
    public long? FileSize { get; init; }
    public Instant? FileModified { get; init; }
    public Guid? MediaId { get; init; }
    public string? MediaType { get; init; }
    public string? MediaPath { get; init; }
}
