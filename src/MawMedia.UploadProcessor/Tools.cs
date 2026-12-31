using CliWrap;
using CliWrap.Buffered;

namespace MawMedia.UploadProcessor;

static class Tools
{
    // read, and written too where it says so.  a magick without one of these would call good photos unreadable, and
    // those are deleted
    static readonly (string Format, bool Write)[] _formats = [("JPEG", false), ("PNG", false), ("WEBP", false), ("HEIC", false), ("AVIF", true)];

    public static async Task Check(CancellationToken token)
    {
        await Run("exiftool", ["-ver"], token);
        await Run("ffmpeg", ["-version"], token);
        await Run("ffprobe", ["-version"], token);

        if (FindMissingFormat(await Run("magick", ["-list", "format"], token)) is { } missing)
        {
            throw new InvalidOperationException($"This magick can not do {missing}");
        }
    }

    // lines like "     AVIF* HEIC      rw+   AV1 Image File Format (1.21.2)"
    internal static string? FindMissingFormat(string list)
    {
        var modes = list
            .Split('\n')
            .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(p => p.Length > 2)
            .GroupBy(p => p[0].TrimEnd('*'), p => p[2])
            .ToDictionary(g => g.Key, g => g.First());

        foreach (var (format, write) in _formats)
        {
            if (!modes.TryGetValue(format, out var mode) || mode[0] != 'r' || (write && mode[1] != 'w'))
            {
                return format;
            }
        }

        return null;
    }

    static async Task<string> Run(string tool, string[] args, CancellationToken token)
    {
        using var cmd = Cli.Wrap(tool).WithArguments(args).ExecuteBufferedAsync(token);

        return (await cmd).StandardOutput;
    }
}
