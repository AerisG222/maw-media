using MawMedia.Models;
using NodaTime;

namespace MawMedia.Services.Abstractions;

// what a view only link shows, to somebody of whom nothing else is known.  running the links is
// IShareLinkRepository
public interface ISharedRepository
{
    // null for one that is off, has ended or never was
    Task<OpenedLink?> Open(string linkToken, CancellationToken token = default);

    // the file urls are filesUrl with the id of the file after it.  null once the link has
    // stopped working
    Task<SharedCategory?> GetCategory(Guid linkId, string filesUrl, CancellationToken token = default);

    // the path as stored, or null for a file the link does not show
    Task<string?> GetFilePath(Guid linkId, Guid fileId, CancellationToken token = default);
}

public sealed record OpenedLink(Guid Id, Instant? Expires);
