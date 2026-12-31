namespace MawMedia.Processing.Scale;

// what to scale.  the dimensions are as displayed (see ExifInfo.GetDisplayDimensions).  they are given rather than
// read from the file, as it can stand in for another: a dng made from the nef that was taken.
public sealed record MediaSource(
    FileInfo File,
    MediaType Type,
    int Width,
    int Height,
    float? Duration = null
);
