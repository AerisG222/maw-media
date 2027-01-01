using MawMedia.Processing.Scale;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Options;

namespace MawMedia.Services;

// what is made of uploaded files, on disk:
//
//   {assets}/uploads/.incoming/{claim id}/{scale}                     while it arrives, or {scale}.poster
//   {assets}/uploads/{year}/{date}/{media id}/{scale}/{slug}.avif     from when its task is done
//
// the date is when the first of them was made, which is when the media was: see DateFolder
//
// 'uploads' is the only part of the assets the api can write to.  what the publisher puts beside it is out
// of its reach (deploy/templates/kube.yml.j2).  one disk, so that moving a file there takes no time.
public sealed class ProcessingStore
{
    const string FOLDER = "uploads";
    const string INCOMING = ".incoming";

    static readonly HashSet<string> _scales = [.. ScaleSpec.AllScales.Select(s => s.Code)];

    readonly string _root;
    readonly string _incoming;
    readonly long _maxFileBytes;
    readonly long _minFreeBytes;

    public ProcessingStore(
        IOptions<AssetConfig> assets,
        IOptions<UploadConfig> upload
    )
    {
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(upload);
        ArgumentException.ThrowIfNullOrWhiteSpace(assets.Value.RootDirectory);

        _root = Path.Combine(Path.GetFullPath(assets.Value.RootDirectory), FOLDER);
        _incoming = Path.Combine(_root, INCOMING);
        _maxFileBytes = upload.Value.MaxFileBytes;
        _minFreeBytes = upload.Value.MinFreeBytes;
    }

    // the only names there are, so that none can lead elsewhere
    public static bool IsScale(string scale) => _scales.Contains(scale);

    public bool HasRoomFor(long bytes)
    {
        // how much is left can not be asked of one that is not there
        Directory.CreateDirectory(_incoming);

        return new DriveInfo(_incoming).AvailableFreeSpace - bytes >= _minFreeBytes;
    }

    // the first chunk starts a file over, so that one can be sent again whatever became of it
    public async Task<(AppendOutcome Outcome, long ReceivedBytes)> Append(Guid claimId, string scale, bool isPoster, long offset, long length, Stream content, CancellationToken token)
    {
        var path = Incoming(claimId, scale, isPoster);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // one that nothing came of yet is out of place, rather than a claim that is gone
        if (offset > 0 && !File.Exists(path))
        {
            return (AppendOutcome.OutOfPlace, 0);
        }

        return await ChunkFile.Append(path, offset == 0 ? FileMode.Create : FileMode.Open, offset, length, _maxFileBytes, content, token);
    }

    // whether a file is all there, and what it is said to be.  not that it is whole: whoever made it
    // has looked at that, and the api has nothing to do so with
    public bool IsComplete(Guid claimId, string scale, bool isPoster, bool isVideo, long bytes)
    {
        var path = Incoming(claimId, scale, isPoster);

        if (ChunkFile.GetLength(path) != bytes)
        {
            return false;
        }

        // both begin with a box that says what the file is
        var start = new byte[12];

        using var file = File.OpenRead(path);

        if (file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) < start.Length || !start.AsSpan(4, 4).SequenceEqual("ftyp"u8))
        {
            return false;
        }

        return start.AsSpan(8, 4).SequenceEqual("avif"u8) != isVideo;
    }

    // the address it then has, as media.file has it
    public static string BuildPath(Guid mediaId, string scale, string fileName) =>
        $"{Constants.AssetBaseUrl}/{FOLDER}/{DateFolder.For(mediaId)}/{mediaId}/{scale}/{fileName}";

    public void Publish(Guid claimId, string scale, bool isPoster, Guid mediaId, string fileName)
    {
        var path = Path.Combine(MediaDir(mediaId), scale, fileName);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        File.Move(Incoming(claimId, scale, isPoster), path, overwrite: true);
    }

    // of something that did not become a photo after all
    public void DeleteMedia(Guid mediaId) => Delete(MediaDir(mediaId));

    public void Discard(Guid claimId) => Delete(Path.Combine(_incoming, claimId.ToString()));

    // all that something was sent for and is still here
    public IReadOnlyList<Guid> GetClaims() =>
        Directory.Exists(_incoming)
            ? [.. Directory.EnumerateDirectories(_incoming).Select(d => Guid.TryParse(Path.GetFileName(d), out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty)]
            : [];

    string MediaDir(Guid mediaId) => Path.Combine(_root, DateFolder.For(mediaId), mediaId.ToString());

    string Incoming(Guid claimId, string scale, bool isPoster)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(IsScale(scale), false, nameof(scale));

        return Path.Combine(_incoming, claimId.ToString(), isPoster ? $"{scale}.poster" : scale);
    }

    static void Delete(string dir)
    {
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, true);
        }
    }
}
