namespace MawMedia.Jobs.ArchiveUploads;

// where second copies go.  it is only ever added to.  one that is there already stays as it is, and is no
// failure: an earlier pass was stopped before it could say so
internal interface IArchiveStore
{
    Task Add(string key, FileInfo file, byte[] sha256, CancellationToken token);
    Task Add(string key, byte[] content, CancellationToken token);
}
