using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using CliWrap;
using CliWrap.Buffered;
using MawMedia.Processing;
using MawMedia.Processing.Metadata;
using MawMedia.Processing.Scale;
using Microsoft.Extensions.Logging;

namespace MawMedia.UploadProcessor;

sealed record InspectedSource(MediaSource Source, JsonElement? Metadata);

// finds out what was uploaded, by somebody who may not mean well
sealed class SourceInspector(ILogger<SourceInspector> log)
{
    // more than any camera makes (200 megapixels, by some phones), and still little enough to decode
    const long MAX_PHOTO_PIXELS = 300_000_000;
    const long MAX_VIDEO_PIXELS = 8192 * 8192;
    const int MAX_SIDE = 32_000;

    // these say where and when it was put here, rather than anything about the photo
    static readonly string[] _aboutTheCopy = ["FileName", "Directory", "FileModifyDate", "FileAccessDate", "FileInodeChangeDate", "FilePermissions"];

    readonly ExifExporter _exifExporter = new();
    readonly DurationInspector _durationInspector = new();

    // the file is renamed, so that what it is called is what it is
    public async Task<InspectedSource> Inspect(FileInfo file, CancellationToken token)
    {
        var type = await Detect(file, token)
            ?? throw new UnusableFileException("This is not one of the formats that can be shown");

        file.MoveTo($"{file.FullName}{type.Extension}");

        var exif = await ReadExif(file, token);
        var metadata = exif == null ? (JsonElement?)null : WithoutTheCopy(exif.Json);

        if (type.MediaType == MediaType.Image)
        {
            var (width, height) = await GetPhotoSize(file, token);

            Check(width, height, MAX_PHOTO_PIXELS);

            return new InspectedSource(new MediaSource(file, MediaType.Image, width, height), metadata);
        }

        var (videoWidth, videoHeight) = exif?.GetDisplayDimensions(MediaType.Video)
            ?? throw new UnusableFileException("This is not a video that can be read");

        Check(videoWidth, videoHeight, MAX_VIDEO_PIXELS);

        var duration = await _durationInspector.Inspect(file, token);

        return new InspectedSource(new MediaSource(file, MediaType.Video, videoWidth, videoHeight, duration), metadata);
    }

    static async Task<SourceType?> Detect(FileInfo file, CancellationToken token)
    {
        var header = new byte[SourceType.HEADER_BYTES];

        await using var stream = file.OpenRead();

        var length = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, token);

        return SourceType.Detect(header.AsSpan(0, length));
    }

    // a photo is no worse for having none that can be read
    async Task<ExifInfo?> ReadExif(FileInfo file, CancellationToken token)
    {
        try
        {
            return await _exifExporter.Export(file, token);
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            log.LogWarning("No metadata: {ERROR}", ex.Message);

            return null;
        }
    }

    // from magick rather than exiftool, as it is the one that will scale it.  only reads the header.
    // a heic is turned already, whatever its exif says, and says so here as well
    static async Task<(int Width, int Height)> GetPhotoSize(FileInfo file, CancellationToken token)
    {
        using var cmd = Cli
            .Wrap("magick")
            .WithArguments(["identify", "-ping", "-format", "%w %h %[orientation]", $"{file.FullName}[0]"])
            .WithValidation(CommandResultValidation.None)
            .ExecuteBufferedAsync(token);

        var result = await cmd;

        // killed, for one, which says nothing about the photo
        if (result.ExitCode >= 128)
        {
            throw new ExternalToolException("magick", result.ExitCode, result.StandardError);
        }

        var parts = result.StandardOutput.Split(' ');

        if (
            result.ExitCode != 0 ||
            parts.Length != 3 ||
            !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var width) ||
            !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var height)
        )
        {
            throw new UnusableFileException($"This is not a photo that can be read: {result.StandardError.Trim()}");
        }

        return parts[2].Trim() is "LeftTop" or "RightTop" or "RightBottom" or "LeftBottom"
            ? (height, width)
            : (width, height);
    }

    static void Check(int width, int height, long maxPixels)
    {
        if (width <= 0 || height <= 0)
        {
            throw new UnusableFileException("There is no picture in this");
        }

        if (width > MAX_SIDE || height > MAX_SIDE || (long)width * height > maxPixels)
        {
            throw new UnusableFileException($"This is too large, at {width} x {height}");
        }
    }

    static JsonElement WithoutTheCopy(JsonElement json)
    {
        var copy = JsonObject.Create(json)!;

        copy.Remove("SourceFile");

        if (copy["File"] is JsonObject file)
        {
            foreach (var name in _aboutTheCopy)
            {
                file.Remove(name);
            }
        }

        return JsonSerializer.SerializeToElement(copy);
    }
}
