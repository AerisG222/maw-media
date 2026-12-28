using MawMedia.Models;
using NodaTime;

namespace MawMedia.Services.Abstractions;

public interface ICategoryRepository
{
    Task<IEnumerable<short>> GetCategoryYears(Guid userId, CancellationToken token = default);
    Task<IEnumerable<Category>> GetCategories(Guid userId, string baseUrl, short? year = null, CancellationToken token = default);
    Task<IEnumerable<Category>> GetCategoryUpdates(Guid userId, Instant date, string baseUrl, CancellationToken token = default);
    Task<Category?> GetCategory(Guid userId, Guid categoryId, string baseUrl, CancellationToken token = default);
    Task<IEnumerable<Media>> GetCategoryMedia(Guid userId, string baseUrl, Guid categoryId, CancellationToken token = default);
    Task<IEnumerable<Gps>> GetCategoryMediaGps(Guid userId, Guid categoryId, CancellationToken token = default);
    Task<IEnumerable<Guid>> GetCategoriesWithoutGps(Guid userId, short? year, CancellationToken token = default);

    // the caller's own, with or without photos, and for an admin every draft
    Task<IReadOnlyList<ManagedCategory>> GetManagedCategories(Guid userId, CancellationToken token = default);

    // null when the caller may change neither it nor who sees it
    Task<ManagedCategory?> GetManagedCategory(Guid userId, Guid categoryId, CancellationToken token = default);

    // null when the caller may not
    Task<Guid?> CreateCategory(Guid userId, string name, LocalDate effectiveDate, bool inLibrary, CancellationToken token = default);

    // false when there is none that the caller may change
    Task<bool> UpdateCategory(Guid userId, Guid categoryId, string name, LocalDate effectiveDate, CancellationToken token = default);

    Task<bool> SetIsFavorite(Guid userId, Guid categoryId, bool isFavorite, CancellationToken token = default);
    Task<CategoryTeaserOutcome> SetTeaserMedia(Guid userId, Guid categoryId, Guid mediaId, CancellationToken token = default);

    // the groups a category is granted to - who may see it.  for its owner, or with category:share;
    // see media.set_category_groups for what is refused, and why.
    Task<CategoryGroupsLookup> GetCategoryGroups(Guid userId, Guid categoryId, CancellationToken token = default);
    Task<CategoryGroupsResult> SetCategoryGroups(Guid userId, Guid categoryId, Guid[] groupIds, CancellationToken token = default);
    Task<SearchResult<Category>> Search(Guid userId, string baseUrl, string searchTerm, int offset, int limit, bool favoritesOnly = false, string? mediaType = null, CancellationToken token = default);
}
