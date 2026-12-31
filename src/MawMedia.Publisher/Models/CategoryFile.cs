using MawMedia.Processing.Scale;

namespace MawMedia.Publisher.Models;

// a file of a media as the database will have it.  the path is its web address
public sealed record CategoryFile(
    Guid Id,
    ScaleSpec Scale,
    string Path,
    int Width,
    int Height,
    long Bytes
);
