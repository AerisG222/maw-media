using MawMedia.Processing.Work;

namespace MawMedia.Processing.Scale;

public sealed class MediaScaler
{
    // videos up to this size are decoded once and all scales are encoded at the same time.  larger videos (ex: 4k)
    // use too much memory when all encoders run at once, so their scales are encoded one at a time
    const long MAX_SINGLE_DECODE_PIXELS = 1920 * 1080;

    readonly PhotoScaler _photoScaler = new();
    readonly VideoScaler _videoScaler = new();

    // makes every scale the media needs, each in a directory of dst named after the scale.  a file already there is
    // kept if it is valid, so this can be run again after a failure.  intermediary files are written beside the source.
    public Task<IReadOnlyList<ScaledFile>> Scale(MediaSource source, DirectoryInfo dst, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(source);

        return Scale(
            source,
            dst,
            [.. ScalePlan.For(source.Width, source.Height, source.Type == MediaType.Video)],
            (long)source.Width * source.Height <= MAX_SINGLE_DECODE_PIXELS,
            token);
    }

    // only what one stage makes.  one size of a video at a time, as the program that does this has little memory
    public Task<IReadOnlyList<ScaledFile>> Scale(ProcessingStage stage, MediaSource source, DirectoryInfo dst, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(source);

        return Scale(source, dst, [.. ScalePlan.PlanStage(stage, source.Type, source.Width, source.Height)], singleDecode: false, token);
    }

    async Task<IReadOnlyList<ScaledFile>> Scale(MediaSource source, DirectoryInfo dst, IReadOnlyList<(ScaleSpec Scale, bool IsMaxFit)> scales, bool singleDecode, CancellationToken token)
    {
        var results = new List<ScaledFile>();

        // the max-fit scale (largest scale the media already fits within) has the same dimensions as 'full', so
        // rather than encoding it again, defer it and copy the 'full' output once that has been produced
        var fullResults = new Dictionary<bool, ScaledFile>();
        var deferred = new List<(int Index, ScaleSpec Scale)>();

        var toScale = new List<ScaleSpec>();

        foreach (var (scale, isMaxFit) in scales)
        {
            // unless there is no 'full' to copy, as in all stages but the last
            if (isMaxFit && scales.Any(s => s.Scale.Width == int.MaxValue && s.Scale.IsPoster == scale.IsPoster))
            {
                deferred.Add((results.Count + toScale.Count + deferred.Count, scale));
                continue;
            }

            toScale.Add(scale);
        }

        var scaled = source.Type switch
        {
            // photos are scaled to all sizes in a single pass so the source is only decoded once
            MediaType.Image => await _photoScaler.Scale(source.File, dst.FullName, toScale, token),
            MediaType.Video => await _videoScaler.Scale(source.File, dst.FullName, toScale, source.Duration, singleDecode, token),
            _ => throw new InvalidOperationException($"Unexpected media type: {source.Type}")
        };

        results.AddRange(scaled);

        foreach (var result in scaled.Where(r => r.Scale.Width == int.MaxValue))
        {
            fullResults[result.Scale.IsPoster] = result;
        }

        // insert in original scale order so the results look the same as before
        foreach (var (index, scale) in deferred)
        {
            var full = fullResults[scale.IsPoster];
            var scaleDir = dst.CreateSubdirectory(scale.Code);
            var copy = full.File.CopyTo(Path.Combine(scaleDir.FullName, full.File.Name), true);

            results.Insert(index, new ScaledFile(
                scale,
                copy,
                full.Width,
                full.Height,
                full.Bytes
            ));
        }

        // cleanup any intermediary tif files when processing raw files
        if (source.Type == MediaType.Image && RecognizedExtensions.IsRaw(source.File.Name))
        {
            var tif = $"{source.File.FullName}.tif";

            if (File.Exists(tif))
            {
                File.Delete(tif);
            }
        }

        return results;
    }
}
