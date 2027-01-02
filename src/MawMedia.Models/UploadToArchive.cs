namespace MawMedia.Models;

// a published file that has no second copy yet - see media.get_uploads_to_archive
public sealed record UploadToArchive
{
    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public Guid MediaId { get; init; }
    public string FileName { get; init; } = "";
    public long FileSize { get; init; }
    public byte[] Sha256 { get; init; } = [];
}
