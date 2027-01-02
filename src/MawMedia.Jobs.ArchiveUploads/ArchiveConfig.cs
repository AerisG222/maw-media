namespace MawMedia.Jobs.ArchiveUploads;

// the "Archive" config section.  how often it runs is the systemd timer's to say - see
// deploy/templates/maw-media-archive-uploads.timer.j2
public sealed class ArchiveConfig
{
    // never in appsettings.json: only a deploy to production names the real one (deploy/vars/maw-media.yml), so that
    // test data does not end up there, where it is paid for and can not be taken back
    public string Bucket { get; set; } = "";

    public string Region { get; set; } = "";

    // the folder in the bucket, which the key and the rule against overwriting are for (deploy/README.md).
    // the publisher's are beside it, by year
    public string Prefix { get; set; } = "uploads";

    // cheapest to keep, and takes up to two days to get back
    public string StorageClass { get; set; } = "DEEP_ARCHIVE";

    // secrets: from the environment, never the command line, where every user on the host could read them
    public string AccessKeyId { get; set; } = "";
    public string SecretAccessKey { get; set; } = "";

    public IEnumerable<string> FindMissing()
    {
        foreach (var (name, value) in new[]
        {
            (nameof(Bucket), Bucket),
            (nameof(Region), Region),
            (nameof(Prefix), Prefix),
            (nameof(AccessKeyId), AccessKeyId),
            (nameof(SecretAccessKey), SecretAccessKey)
        })
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                yield return name;
            }
        }
    }
}
