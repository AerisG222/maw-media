using MawMedia.Models;
using MawMedia.Services.Abstractions;
using MawMedia.Services.Models;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MawMedia.Services;

public sealed class SubmissionRepository
    : BaseRepository, ISubmissionRepository
{
    readonly IAssetPathBuilder _assetPathBuilder;
    readonly ISearchRefresher _search;

    public SubmissionRepository(
        ILogger<SubmissionRepository> log,
        NpgsqlConnection conn,
        IAssetPathBuilder assetPathBuilder,
        ISearchRefresher search
    ) : base(log, conn)
    {
        ArgumentNullException.ThrowIfNull(assetPathBuilder);
        ArgumentNullException.ThrowIfNull(search);

        _assetPathBuilder = assetPathBuilder;
        _search = search;
    }

    public async Task<IReadOnlyList<Submission>> GetSubmissions(Guid userId, string baseUrl, CancellationToken token = default) =>
        await InternalGetSubmissions(userId, baseUrl, null, token);

    public async Task<CategorySubmissions?> GetCategorySubmissions(Guid userId, string baseUrl, Guid categoryId, CancellationToken token = default)
    {
        var mode = await ExecuteScalar<string?>("SELECT media.get_add_media_mode(@userId, @categoryId);", new { userId, categoryId }, token);
        var submissions = await InternalGetSubmissions(userId, baseUrl, categoryId, token);

        // somebody who no longer sees the category still has what they added to it
        if (mode == null
            && submissions.Count == 0
            && !await ExecuteScalar<bool>("SELECT EXISTS (SELECT 1 FROM media.user_category WHERE user_id = @userId AND category_id = @categoryId);", new { userId, categoryId }, token))
        {
            return null;
        }

        // whoever may publish is also who decides: media.get_add_media_mode
        return new CategorySubmissions(mode != null, mode == "submit", mode == "publish", submissions);
    }

    public async Task<IReadOnlyList<UnfiledMedia>> GetUnfiledMedia(Guid userId, string baseUrl, CancellationToken token = default) =>
        (await Query<UnfiledMediaRecord>("SELECT * FROM media.get_unfiled_media(@userId, TRUE);", new { userId }, token))
            .GroupBy(r => r.MediaId)
            .Select(g =>
            {
                var first = g.First();

                return new UnfiledMedia(
                    g.Key,
                    first.MediaSlug,
                    first.MediaType,
                    first.Created,
                    g.Select(r => BuildFile(baseUrl, r.FileId, r.FileScale, r.FileType, r.FilePath)).ToList()
                );
            })
            .ToList();

    public async Task<AccessOutcome> Add(Guid userId, Guid categoryId, Guid[] mediaIds, bool wait, CancellationToken token = default) =>
        await Run("SELECT media.add_category_media(@userId, @categoryId, @mediaIds, @wait);", new { userId, categoryId, mediaIds = Once(mediaIds), wait }, token);

    public async Task<AccessOutcome> Remove(Guid userId, Guid categoryId, Guid[] mediaIds, CancellationToken token = default) =>
        await Run("SELECT media.remove_category_media(@userId, @categoryId, @mediaIds);", new { userId, categoryId, mediaIds = Once(mediaIds) }, token);

    public async Task<AccessOutcome> Move(Guid userId, Guid categoryId, Guid[] mediaIds, Guid toCategoryId, CancellationToken token = default) =>
        await Run("SELECT media.move_category_media(@userId, @categoryId, @mediaIds, @toCategoryId);", new { userId, categoryId, mediaIds = Once(mediaIds), toCategoryId }, token);

    public async Task<AccessOutcome> Approve(Guid userId, Guid categoryId, Guid[] mediaIds, Guid[]? groupIds, CancellationToken token = default) =>
        await Run("SELECT media.approve_category_media(@userId, @categoryId, @mediaIds, @groupIds);", new { userId, categoryId, mediaIds = Once(mediaIds), groupIds }, token);

    public async Task<AccessOutcome> Decline(Guid userId, Guid categoryId, Guid[] mediaIds, string? reason, CancellationToken token = default) =>
        await Run("SELECT media.decline_category_media(@userId, @categoryId, @mediaIds, @reason);", new { userId, categoryId, mediaIds = Once(mediaIds), reason }, token);

    async Task<List<Submission>> InternalGetSubmissions(Guid userId, string baseUrl, Guid? categoryId, CancellationToken token) =>
        (await Query<SubmissionRecord>("SELECT * FROM media.get_submissions(@userId, @categoryId, TRUE);", new { userId, categoryId }, token))
            .GroupBy(r => (r.CategoryId, r.MediaId))
            .Select(g =>
            {
                var first = g.First();

                return new Submission(
                    new Media(
                        first.MediaId,
                        first.MediaSlug,
                        first.CategoryId,
                        first.CategoryYear,
                        first.CategorySlug,
                        first.MediaType,
                        false,
                        g.Select(r => BuildFile(baseUrl, r.FileId, r.FileScale, r.FileType, r.FilePath)).ToList()
                    ),
                    first.CategoryName,
                    first.CategoryOwnerId,
                    first.SubmittedBy,
                    first.SubmittedByName,
                    first.Created,
                    first.DeclinedAt,
                    first.Reason,
                    first.CanDecide,
                    first.IsYours,
                    first.UploadId is { } uploadId ? new OriginalFile(uploadId, first.FileName!) : null
                );
            })
            .ToList();

    MediaFile BuildFile(string baseUrl, Guid id, string scale, string type, string path) =>
        new(id, scale, type, _assetPathBuilder.Build(baseUrl, path));

    // the audit records them as given
    static Guid[] Once(Guid[] ids) => [.. ids.Distinct()];

    async Task<AccessOutcome> Run(string sql, object param, CancellationToken token)
    {
        var outcome = (AccessOutcome)await ExecuteScalarInTransaction<int>(sql, param, token);

        if (outcome == AccessOutcome.Applied)
        {
            _search.Request();
        }
        else
        {
            _log.LogWarning("Refused a change to the photos in a category: {OUTCOME}", outcome);
        }

        return outcome;
    }
}
