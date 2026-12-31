namespace MawMedia.Services;

public sealed class UploadConfig
{
    const long GB = 1_000_000_000;

    public required string RootDirectory { get; set; }

    // there to stop mistakes.  what protects the disk are the next two
    public long MaxFileBytes { get; set; } = 20 * GB;

    // for each person, unless media.user says otherwise for them
    public long AllowanceBytes { get; set; } = 50 * GB;

    // uploading stops while the disk has less than this left
    public long MinFreeBytes { get; set; } = 20 * GB;

    // how long something half sent is kept after the last of it came
    public int AbandonedAfterDays { get; set; } = 7;
}
