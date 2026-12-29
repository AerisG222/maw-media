using MawMedia.Models;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Logging;
using NodaTime;
using Npgsql;

namespace MawMedia.Services;

public sealed class SharedRepository
    : BaseRepository, ISharedRepository
{
    public SharedRepository(ILogger<SharedRepository> log, NpgsqlConnection conn)
        : base(log, conn)
    {

    }

    public async Task<OpenedLink?> Open(string linkToken, CancellationToken token = default)
    {
        var link = (await ExecuteQueryInTransaction<OpenedRecord>(
            "SELECT * FROM media.open_share_link(@hash);",
            new { hash = SignInToken.Hash(linkToken) },
            token
        ))?.SingleOrDefault();

        return link == null ? null : new OpenedLink(link.Id, link.Expires);
    }

    public async Task<SharedCategory?> GetCategory(Guid linkId, string filesUrl, CancellationToken token = default)
    {
        var category = await QuerySingle<CategoryRecord>("SELECT * FROM media.get_link_category(@linkId);", new { linkId }, token);

        if (category == null)
        {
            return null;
        }

        var files = await Query<FileRecord>("SELECT * FROM media.get_link_media(@linkId);", new { linkId }, token);

        return new SharedCategory(
            category.Name,
            category.EffectiveDate,
            category.CanJoin,
            files
                .GroupBy(f => (f.MediaId, f.MediaType))
                .Select(g => new SharedMedia(
                    g.Key.MediaId,
                    g.Key.MediaType,
                    g.Select(f => new MediaFile(f.FileId, f.FileScale, f.FileType, $"{filesUrl}/{f.FileId}")).ToList()
                ))
                .ToList()
        );
    }

    public async Task<string?> GetFilePath(Guid linkId, Guid fileId, CancellationToken token = default) =>
        await ExecuteScalar<string>("SELECT media.get_link_file(@linkId, @fileId);", new { linkId, fileId }, token);

    sealed class OpenedRecord
    {
        public Guid Id { get; init; }
        public Instant? Expires { get; init; }
    }

    sealed class CategoryRecord
    {
        public string Name { get; init; } = "";
        public LocalDate EffectiveDate { get; init; }
        public bool CanJoin { get; init; }
    }

    sealed class FileRecord
    {
        public Guid MediaId { get; init; }
        public string MediaType { get; init; } = "";
        public Guid FileId { get; init; }
        public string FileType { get; init; } = "";
        public string FileScale { get; init; } = "";
    }
}
