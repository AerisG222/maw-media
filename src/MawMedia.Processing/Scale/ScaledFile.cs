namespace MawMedia.Processing.Scale;

// a file that was made, and where it is
public sealed record ScaledFile(
    ScaleSpec Scale,
    FileInfo File,
    int Width,
    int Height,
    long Bytes
);
