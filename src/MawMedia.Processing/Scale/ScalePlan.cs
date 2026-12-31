using MawMedia.Processing.Work;

namespace MawMedia.Processing.Scale;

// which sizes are made of what
public static class ScalePlan
{
    // to be raised whenever what is made changes: the sizes, or how they are encoded.  the api gives no
    // work to a program with another one, so that one left behind does not make files unlike the rest
    public const int SETTINGS_VERSION = 1;

    static readonly HashSet<string> _small = ["qqvg", "qqvg-fill", "qvg", "qvg-fill", "nhd"];

    // everything, for whoever makes it all at once
    public static IEnumerable<(ScaleSpec Scale, bool IsMaxFit)> For(int width, int height, bool includePosters)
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

    // what one stage makes, and so what the api expects of it.  every size is in exactly one of them.
    // none, where there is nothing for it to do: a photo is not played, and a small one has nothing
    // large
    public static IReadOnlyList<ScaleSpec> ForStage(ProcessingStage stage, MediaType type, int width, int height) =>
        [.. PlanStage(stage, type, width, height).Select(s => s.Scale)];

    internal static IEnumerable<(ScaleSpec Scale, bool IsMaxFit)> PlanStage(ProcessingStage stage, MediaType type, int width, int height) =>
        For(width, height, includePosters: type == MediaType.Video)
            .Where(s => GetStage(s.Scale, type) == stage);

    static ProcessingStage GetStage(ScaleSpec scale, MediaType type)
    {
        var moves = type == MediaType.Video && !scale.IsPoster;

        if (_small.Contains(scale.Code))
        {
            return moves ? ProcessingStage.Play : ProcessingStage.Preview;
        }

        return scale.Code == "full-hd" && !moves
            ? ProcessingStage.View
            : ProcessingStage.Rest;
    }
}
