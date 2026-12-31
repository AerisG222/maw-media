using MawMedia.Processing;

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
    public async Task<IReadOnlyList<ScaledFile>> Scale(MediaSource source, DirectoryInfo dst)
    {
        var results = new List<ScaledFile>();
        var scales = GetScalesForDimensions(source.Width, source.Height, source.Type == MediaType.Video);

        // the max-fit scale (largest scale the media already fits within) has the same dimensions as 'full', so
        // rather than encoding it again, defer it and copy the 'full' output once that has been produced
        var fullResults = new Dictionary<bool, ScaledFile>();
        var deferred = new List<(int Index, ScaleSpec Scale)>();

        var toScale = new List<ScaleSpec>();

        foreach (var (scale, isMaxFit) in scales)
        {
            if (isMaxFit)
            {
                deferred.Add((results.Count + toScale.Count + deferred.Count, scale));
                continue;
            }

            toScale.Add(scale);
        }

        var scaled = source.Type switch
        {
            // photos are scaled to all sizes in a single pass so the source is only decoded once
            MediaType.Image => await _photoScaler.Scale(source.File, dst.FullName, toScale),
            MediaType.Video => await _videoScaler.Scale(source.File, dst.FullName, toScale, source.Duration, (long)source.Width * source.Height <= MAX_SINGLE_DECODE_PIXELS),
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

    internal static IEnumerable<(ScaleSpec Scale, bool IsMaxFit)> GetScalesForDimensions(int width, int height, bool includePosters)
    {
        string? maxScaleCode = null;

        foreach (var scale in ScaleSpec.AllScales)
        {
            if (scale.IsPoster && !includePosters)
            {
                continue;
            }

            // keep 'full' size which will be used for downloads
            if (scale.Width == int.MaxValue)
            {
                yield return (scale, false);
                continue;
            }

            // if either dimension is greater than the scale bounds, scale it
            if (width > scale.Width || height > scale.Height)
            {
                yield return (scale, false);
            }
            else if (maxScaleCode == null || string.Equals(scale.Code, maxScaleCode))
            {
                maxScaleCode = scale.Code;

                // if we are here, the item fits in the scale bounds, return this last scale so that we can keep the
                // highest res that fits.  it will match the 'full' dimensions, so it gets copied from 'full'
                yield return (scale, true);
            }
        }
    }
}
