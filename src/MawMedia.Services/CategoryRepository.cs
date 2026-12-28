using MawMedia.Models;
using MawMedia.Services.Abstractions;
using MawMedia.Services.Models;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using NodaTime;
using Npgsql;

namespace MawMedia.Services;

public sealed class CategoryRepository
    : BaseRepository, ICategoryRepository
{
    const int SEARCH_LIMIT_MAX = 250;

    readonly HybridCache _cache;
    readonly IAssetPathBuilder _assetPathBuilder;
    readonly ISearchRefresher _search;

    public CategoryRepository(
        ILogger<CategoryRepository> log,
        NpgsqlConnection conn,
        HybridCache cache,
        IAssetPathBuilder assetPathBuilder,
        ISearchRefresher search
    ) : base(log, conn)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(assetPathBuilder);
        ArgumentNullException.ThrowIfNull(search);

        _cache = cache;
        _assetPathBuilder = assetPathBuilder;
        _search = search;
    }

    public async Task<IEnumerable<short>> GetCategoryYears(Guid userId, CancellationToken token = default)
    {
        return await Query<short>(
            "SELECT * FROM media.get_category_years(@userId);",
            new
            {
                userId
            },
            token
        );
    }

    public async Task<IEnumerable<Category>> GetCategories(Guid userId, string baseUrl, short? year = null, CancellationToken token = default) =>
        await InternalGetCategories(userId, baseUrl, year: year, token: token);

    public async Task<IEnumerable<Category>> GetCategoryUpdates(Guid userId, Instant date, string baseUrl, CancellationToken token = default) =>
        await InternalGetCategories(userId, baseUrl, modifiedAfter: date, token: token);

    public async Task<Category?> GetCategory(Guid userId, Guid categoryId, string baseUrl, CancellationToken token = default) =>
        (await InternalGetCategories(userId, baseUrl, categoryId, token: token))
            .SingleOrDefault();

    public async Task<IEnumerable<Gps>> GetCategoryMediaGps(Guid userId, Guid categoryId, CancellationToken token = default)
    {
        var recs = await Query<GpsRecord>(
            "SELECT * FROM media.get_media_gps(@userId, NULL, @categoryId);",
            new
            {
                userId,
                categoryId
            },
            token
        );

        return recs.Select(r => r.ToGps());
    }

    public async Task<IReadOnlyList<ManagedCategory>> GetManagedCategories(Guid userId, CancellationToken token = default) =>
        await QueryManagedCategories(userId, null, token);

    public async Task<ManagedCategory?> GetManagedCategory(Guid userId, Guid categoryId, CancellationToken token = default) =>
        (await QueryManagedCategories(userId, categoryId, token)).SingleOrDefault();

    async Task<List<ManagedCategory>> QueryManagedCategories(Guid userId, Guid? categoryId, CancellationToken token) =>
        (await Query<ManagedCategoryRecord>("SELECT * FROM media.get_managed_categories(@userId, @categoryId);", new { userId, categoryId }, token))
            .Select(c => new ManagedCategory(
                c.Id,
                c.Year,
                c.Slug,
                c.Name,
                c.EffectiveDate,
                c.Modified,
                c.OwnerId,
                c.OwnerName,
                c.IsDraft,
                c.MediaCount
            ))
            .ToList();

    public async Task<Guid?> CreateCategory(Guid userId, string name, LocalDate effectiveDate, bool inLibrary, CancellationToken token = default)
    {
        var id = Guid.CreateVersion7();

        var result = await ExecuteScalarInTransaction<int>(
            "SELECT media.create_category(@userId, @id, @name, @effectiveDate, @inLibrary);",
            new { userId, id, name, effectiveDate, inLibrary },
            token
        );

        if (result == 0)
        {
            return id;
        }

        _log.LogWarning("Unable to create category - user {USER} may not", userId);

        return null;
    }

    public async Task<bool> UpdateCategory(Guid userId, Guid categoryId, string name, LocalDate effectiveDate, CancellationToken token = default)
    {
        var result = await ExecuteScalarInTransaction<int>(
            "SELECT media.update_category(@userId, @categoryId, @name, @effectiveDate);",
            new { userId, categoryId, name, effectiveDate },
            token
        );

        if (result == 0)
        {
            _search.Request();

            return true;
        }

        _log.LogWarning("Unable to update category - user {USER} may not change category {CATEGORY}, or it does not exist", userId, categoryId);

        return false;
    }

    public async Task<bool> SetIsFavorite(Guid userId, Guid categoryId, bool isFavorite, CancellationToken token = default)
    {
        var result = await ExecuteScalarInTransaction<int>(
            "SELECT * FROM media.favorite_category(@userId, @categoryId, @isFavorite);",
            new
            {
                userId,
                categoryId,
                isFavorite
            },
            token
        );

        if (result == 0)
        {
            return true;
        }

        _log.LogWarning("Unable to set favorite category - user {USER} does not have access to category {CATEGORY} or category does not exist!", userId, categoryId);

        return false;
    }

    public async Task<CategoryTeaserOutcome> SetTeaserMedia(Guid userId, Guid categoryId, Guid mediaId, CancellationToken token = default)
    {
        var result = await ExecuteScalarInTransaction<int>(
            "SELECT * FROM media.set_category_teaser(@userId, @categoryId, @mediaId);",
            new
            {
                userId,
                categoryId,
                mediaId
            },
            token
        );

        switch (result)
        {
            case 0:
                return CategoryTeaserOutcome.Ok;

            case 3:
                _log.LogWarning("Unable to set category teaser - media {MEDIA} is restricted to fewer groups than category {CATEGORY} grants", mediaId, categoryId);

                return CategoryTeaserOutcome.MediaRestricted;

            default:
                _log.LogWarning("Unable to set category teaser - user {USER} does not have access to category {CATEGORY} or media {MEDIA} - or category/media does not exist!", userId, categoryId, mediaId);

                return CategoryTeaserOutcome.NotFound;
        }
    }

    public async Task<CategoryGroupsLookup> GetCategoryGroups(Guid userId, Guid categoryId, CancellationToken token = default)
    {
        var row = await QuerySingle<MediaGroupsRow>(
            "SELECT * FROM media.get_category_groups(@userId, @categoryId);",
            new
            {
                userId,
                categoryId
            },
            token
        );

        return row?.Result switch
        {
            0 => new CategoryGroupsLookup(CategoryGroupsOutcome.Ok, row.GroupIds ?? []),
            1 => new CategoryGroupsLookup(CategoryGroupsOutcome.NotAllowed, []),
            _ => new CategoryGroupsLookup(CategoryGroupsOutcome.NotFound, [])
        };
    }

    public async Task<CategoryGroupsResult> SetCategoryGroups(Guid userId, Guid categoryId, Guid[] groupIds, CancellationToken token = default)
    {
        var rows = (await ExecuteQueryInTransaction<CategoryGroupOutcomeRow>(
            "SELECT * FROM media.set_category_groups(@userId, @categoryId, @groupIds);",
            new
            {
                userId,
                categoryId,
                groupIds
            },
            token
        ))?.ToList() ?? [];

        if (rows.Any(r => r.Outcome == "not_admin"))
        {
            return new CategoryGroupsResult(CategoryGroupsOutcome.NotAllowed, []);
        }

        if (rows.Any(r => r.Outcome == "not_found"))
        {
            return new CategoryGroupsResult(CategoryGroupsOutcome.NotFound, []);
        }

        var problems = rows
            .Where(r => r.Outcome != "applied")
            .Select(r => new CategoryGroupsProblem(r.AffectedMediaId, r.Outcome, r.Detail))
            .ToList();

        if (problems.Count == 0)
        {
            return new CategoryGroupsResult(CategoryGroupsOutcome.Ok, []);
        }

        _log.LogWarning("Unable to set groups for category {CATEGORY} - user {USER} was refused for {PROBLEMS}", categoryId, userId, string.Join(", ", problems.Select(p => p.Reason).Distinct()));

        return new CategoryGroupsResult(CategoryGroupsOutcome.Invalid, problems);
    }

    public async Task<IEnumerable<Media>> GetCategoryMedia(Guid userId, string baseUrl, Guid categoryId, CancellationToken token = default) =>
        await InternalGetCategoryMedia(userId, baseUrl, categoryId, token);

    public async Task<SearchResult<Category>> Search(
        Guid userId,
        string baseUrl,
        string searchTerm,
        int offset,
        int limit,
        bool favoritesOnly = false,
        string? mediaType = null,
        CancellationToken token = default
    )
    {
        if (offset < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), offset, "Offset must be greater than or equal to 0.");
        }

        if (limit < 1 || limit > SEARCH_LIMIT_MAX)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), limit, $"Limit must be between 1 and {SEARCH_LIMIT_MAX}.");
        }

        var results = await Query<CategoryAndTeaser>(
            "SELECT * FROM media.search_categories(@userId, @searchTerm, @offset, @limit, @excludeSrcFiles, @favoritesOnly, @mediaType);",
            new
            {
                userId,
                searchTerm,
                offset,
                limit = limit + 1,
                excludeSrcFiles = true,
                favoritesOnly,
                mediaType
            },
            token
        );

        var categories = (await ConvertToCategories(userId, results, baseUrl, token)).ToList();
        var hasMore = categories.Count > limit;

        return new SearchResult<Category>(
            hasMore ? categories.Take(limit) : categories,
            hasMore,
            hasMore ? offset + limit : 0
        );
    }

    public async Task<IEnumerable<Guid>> GetCategoriesWithoutGps(Guid userId, short? year, CancellationToken token = default) =>
        await Query<Guid>(
            "SELECT * FROM media.get_categories_without_gps(@userId, @year)",
            new
            {
                userId,
                year
            },
            token
        );

    async Task<IEnumerable<Category>> InternalGetCategories(
        Guid userId,
        string baseUrl,
        Guid? categoryId = null,
        short? year = null,
        Instant? modifiedAfter = null,
        CancellationToken token = default
    )
    {
        var results = await Query<CategoryAndTeaser>(
            "SELECT * FROM media.get_categories(@userId, @categoryId, @year, @modifiedAfter, @excludeSrcFiles);",
            new
            {
                userId,
                categoryId,
                year,
                modifiedAfter,
                excludeSrcFiles = true
            },
            token
        );

        return await ConvertToCategories(userId, results, baseUrl, token);
    }

    Task<IEnumerable<Category>> ConvertToCategories(
        Guid userId,
        IEnumerable<CategoryAndTeaser> results,
        string baseUrl,
        CancellationToken token = default
    ) => AssembleCategories(userId, results, baseUrl, _assetPathBuilder, _cache, token);

    async Task<IEnumerable<Media>> InternalGetCategoryMedia(
        Guid userId,
        string baseUrl,
        Guid categoryId,
        CancellationToken token = default
    )
    {
        var results = await Query<MediaAndFile>(
            "SELECT * FROM media.get_category_media(@userId, @categoryId, @excludeSrcFiles);",
            new
            {
                userId,
                categoryId,
                excludeSrcFiles = true
            },
            token
        );

        return await AssembleMedia(userId, results, baseUrl, _assetPathBuilder, _cache, token);
    }
}
