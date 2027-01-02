namespace MawMedia.Publisher.Models;

// an original that is on aws, and what it is called in the bucket
public sealed record ArchivedFile(
    Guid MediaId,
    string Key
);
