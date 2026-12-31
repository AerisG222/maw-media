using System.Runtime.InteropServices;
using System.Security.Cryptography;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Options;

namespace MawMedia.Services;

// uploaded files on disk:
//
//   {root}/{user id}/{upload id}/part        while it arrives
//   {root}/{user id}/{upload id}/original    once whole
//
// nothing of a path comes from whoever sends the file.  what UploadService stores is directly in
// {root}/{user id}, so the two do not meet.
public sealed class UploadStore
{
    const string PART = "part";
    const string ORIGINAL = "original";
    const int BUFFER_BYTES = 128 * 1024;

    readonly string _root;
    readonly long _minFreeBytes;

    public UploadStore(IOptions<UploadConfig> config)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(config.Value.RootDirectory);

        _root = Path.GetFullPath(config.Value.RootDirectory);
        _minFreeBytes = config.Value.MinFreeBytes;

        // how much is left can not be asked of one that is not there
        Directory.CreateDirectory(_root);
    }

    public bool HasRoomFor(long bytes) =>
        new DriveInfo(_root).AvailableFreeSpace - bytes >= _minFreeBytes;

    public void Create(Guid userId, Guid uploadId)
    {
        Directory.CreateDirectory(Dir(userId, uploadId));

        using var _ = new FileStream(Part(userId, uploadId), FileMode.CreateNew);
    }

    // of one that is still arriving
    public long GetReceivedBytes(Guid userId, Guid uploadId)
    {
        var part = new FileInfo(Part(userId, uploadId));

        return part.Exists ? part.Length : 0;
    }

    // what was written before a connection broke is kept, as it is in its place
    public async Task<(AppendOutcome Outcome, long ReceivedBytes)> Append(Guid userId, Guid uploadId, long offset, long length, long fileSize, Stream content, CancellationToken token)
    {
        FileStream part;

        try
        {
            // not shared, which is what keeps two requests from writing to it at once
            part = new FileStream(Part(userId, uploadId), FileMode.Open, FileAccess.Write, FileShare.None, BUFFER_BYTES, useAsync: true);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return (AppendOutcome.NotFound, 0);
        }
        catch (IOException)
        {
            return (AppendOutcome.OutOfPlace, GetReceivedBytes(userId, uploadId));
        }

        await using (part)
        {
            if (offset != part.Length)
            {
                return (AppendOutcome.OutOfPlace, part.Length);
            }

            if (length > fileSize - offset)
            {
                return (AppendOutcome.TooMuch, part.Length);
            }

            part.Seek(0, SeekOrigin.End);

            var buffer = new byte[BUFFER_BYTES];
            var left = length;

            // no more than was announced, whatever is sent
            while (left > 0 && await content.ReadAsync(buffer.AsMemory(0, (int)Math.Min(left, buffer.Length)), token) is > 0 and var read)
            {
                await part.WriteAsync(buffer.AsMemory(0, read), CancellationToken.None);
                left -= read;
            }

            await part.FlushAsync(CancellationToken.None);

            return (AppendOutcome.Added, part.Length);
        }
    }

    // the same file under a second name rather than a second file, so that one of 20 GB takes no
    // time and no room.  each can be deleted without the other noticing, and neither is ever changed
    public bool Link(Guid userId, Guid fromUploadId, Guid toUploadId)
    {
        Directory.CreateDirectory(Dir(userId, toUploadId));

        return CreateHardLink(Original(userId, fromUploadId), Original(userId, toUploadId)) == 0;
    }

    // the hash of a file that has arrived, or null when it is not there or not all of it is.  can be
    // done again after it was cut short
    public async Task<byte[]?> Finish(Guid userId, Guid uploadId, long fileSize, CancellationToken token)
    {
        var part = Part(userId, uploadId);
        var original = Original(userId, uploadId);

        if (File.Exists(part) && !File.Exists(original))
        {
            File.Move(part, original);
        }

        var file = new FileInfo(original);

        if (!file.Exists || file.Length != fileSize)
        {
            return null;
        }

        await using var stream = new FileStream(original, FileMode.Open, FileAccess.Read, FileShare.Read, BUFFER_BYTES, FileOptions.Asynchronous | FileOptions.SequentialScan);

        return await SHA256.HashDataAsync(stream, token);
    }

    public string? GetOriginalPath(Guid userId, Guid uploadId)
    {
        var original = Original(userId, uploadId);

        return File.Exists(original) ? original : null;
    }

    public void Delete(Guid userId, Guid uploadId)
    {
        var dir = Dir(userId, uploadId);

        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, true);
        }
    }

    string Dir(Guid userId, Guid uploadId) => Path.Combine(_root, userId.ToString(), uploadId.ToString());
    string Part(Guid userId, Guid uploadId) => Path.Combine(Dir(userId, uploadId), PART);
    string Original(Guid userId, Guid uploadId) => Path.Combine(Dir(userId, uploadId), ORIGINAL);

    // .net has only symbolic links
    [DllImport("libc", EntryPoint = "link", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    static extern int CreateHardLink([MarshalAs(UnmanagedType.LPUTF8Str)] string existing, [MarshalAs(UnmanagedType.LPUTF8Str)] string added);
}
