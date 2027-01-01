using NodaTime;

namespace MawMedia.Services.Models;

sealed record UploadRecord
{
    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public Guid CategoryId { get; init; }
    public string CategoryName { get; init; } = "";
    public string Status { get; init; } = "";
    public string? Reason { get; init; }
    public string FileName { get; init; } = "";
    public long FileSize { get; init; }
    public Instant? FileModified { get; init; }
    public long ReceivedBytes { get; init; }
    public Instant Created { get; init; }
    public string? Processing { get; init; }
}

sealed record UploadAllowanceRecord
{
    public long UsedBytes { get; init; }
    public long? AllowedBytes { get; init; }
}

sealed record UploadFileRecord
{
    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public long FileSize { get; init; }
}

// as in tables/media.upload.sql
static class UploadStatus
{
    public const string Uploading = "uploading";
    public const string Checking = "checking";
    public const string Received = "received";
}
