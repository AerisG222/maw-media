using CliWrap;
using MawMedia.Processing;
using MawMedia.Processing.Metadata;

namespace MawMedia.Processing.Scale;

sealed class PhotoScaler
{
    OutputInspector _inspector = new();

    public async Task<List<ScaledFile>> Scale(
        FileInfo src,
        string baseDir,
        IEnumerable<ScaleSpec> scales,
        CancellationToken token = default
    )
    {
        var dstFilename = $"{Path.GetFileNameWithoutExtension(src.Name)}.avif";
        var targets = scales
            .Select(scale => new ScaleTarget(scale, new FileInfo(Path.Combine(baseDir, scale.Code, dstFilename))))
            .ToList();

        foreach (var target in targets)
        {
            Directory.CreateDirectory(target.Dst.DirectoryName!);
        }

        // see if they exist as we may be trying to reprocess
        var missing = targets.Where(t => !t.Dst.Exists).ToList();

        if (missing.Count > 0)
        {
            await ScaleImage(src, missing, token);
        }

        var info = await _inspector.InspectWithRetry(targets, t => t.Dst, invalid => ScaleImage(src, invalid, token), token);
        var results = new List<ScaledFile>();

        foreach (var target in targets)
        {
            var dims = info[target.Dst.FullName];

            target.Dst.Refresh();

            results.Add(new ScaledFile(
                target.Scale,
                target.Dst,
                dims.Width,
                dims.Height,
                target.Dst.Length
            ));
        }

        return results;
    }

    static async Task ScaleImage(FileInfo src, IReadOnlyList<ScaleTarget> targets, CancellationToken token)
    {
        if (RecognizedExtensions.IsRaw(src.Name))
        {
            var tif = $"{src.FullName}.tif";

            if (!Path.Exists(tif))
            {
                await Cli
                    .Wrap("rawtherapee-cli")
                    .WithArguments(GetRawTherapeeArgs(src.FullName, tif))
                    .ExecuteWithErrorsAsync(token);
            }

            src = new FileInfo(tif);
        }

        await AvifWriter.Write(src.FullName, targets, AvifWriter.PHOTO_QUALITY, token);
    }

    static IEnumerable<string> GetRawTherapeeArgs(string src, string dstTif)
    {
        return [
            "-d",  // default profile
            "-s",  // sidecar pp3 profile (if exists)
            "-t",  // tif output
            "-o", dstTif,
            "-c", src
        ];
    }
}
