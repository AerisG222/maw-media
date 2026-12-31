using MawMedia.Services.Abstractions;

namespace MawMedia.Services;

// a file that arrives in chunks, one after another
static class ChunkFile
{
    const int BUFFER_BYTES = 128 * 1024;

    public static long GetLength(string path)
    {
        var file = new FileInfo(path);

        return file.Exists ? file.Length : 0;
    }

    // what was written before a connection broke is kept, as it is in its place
    public static async Task<(AppendOutcome Outcome, long ReceivedBytes)> Append(string path, FileMode mode, long offset, long length, long maxLength, Stream content, CancellationToken token)
    {
        FileStream file;

        try
        {
            // not shared, which is what keeps two requests from writing to it at once
            file = new FileStream(path, mode, FileAccess.Write, FileShare.None, BUFFER_BYTES, useAsync: true);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return (AppendOutcome.NotFound, 0);
        }
        catch (IOException)
        {
            return (AppendOutcome.OutOfPlace, GetLength(path));
        }

        await using (file)
        {
            if (offset != file.Length)
            {
                return (AppendOutcome.OutOfPlace, file.Length);
            }

            if (length > maxLength - offset)
            {
                return (AppendOutcome.TooMuch, file.Length);
            }

            file.Seek(0, SeekOrigin.End);

            var buffer = new byte[BUFFER_BYTES];
            var left = length;

            // no more than was announced, whatever is sent
            while (left > 0 && await content.ReadAsync(buffer.AsMemory(0, (int)Math.Min(left, buffer.Length)), token) is > 0 and var read)
            {
                await file.WriteAsync(buffer.AsMemory(0, read), CancellationToken.None);
                left -= read;
            }

            await file.FlushAsync(CancellationToken.None);

            return (AppendOutcome.Added, file.Length);
        }
    }
}
