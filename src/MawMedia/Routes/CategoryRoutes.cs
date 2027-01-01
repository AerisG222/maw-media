using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using MawMedia.Authorization.Claims;
using MawMedia.Models;
using MawMedia.Processing.Scale;
using MawMedia.Routes.Extensions;
using MawMedia.Services.Abstractions;
using MawMedia.ViewModels;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using NodaTime;

namespace MawMedia.Routes;

public static class CategoryRoutes
{
    const int SEARCH_LIMIT = 50;
    const string SCALE_FULL = "full";

    // those that show all of a photo
    static readonly List<string> _smallToLarge = [.. ScaleSpec.AllScales.Where(s => !s.IsCropToFill).Select(s => s.Code).Distinct()];

    public const int MAX_NAME_LENGTH = 200;

    public static RouteGroupBuilder MapCategoryRoutes(this RouteGroupBuilder group)
    {
        // TODO: consider removing to force calling by year to effectively implement paging, or add some logic for paging/limiting results
        group
            .MapGet("/", GetCategories)
            .WithName("categories")
            .WithSummary("Categories")
            .WithDescription("Lists categories")
            .RequireAuthorization(AuthorizationPolicies.MediaReader);

        group
            .MapGet("/years", GetCategoryYears)
            .WithName("category-years")
            .WithSummary("Category Years")
            .WithDescription("Lists category years")
            .RequireAuthorization(AuthorizationPolicies.MediaReader);

        group
            .MapGet("/years/{year}", GetCategoriesForYear)
            .WithName("categories-for-years")
            .WithSummary("Categories for Year")
            .WithDescription("Lists categories for a specific year")
            .RequireAuthorization(AuthorizationPolicies.MediaReader);

        group
            .MapGet("/years/{year}/no-gps", GetCategoriesWithoutGps)
            .WithName("categories-without-gps")
            .WithSummary("Categories Without GPS")
            .WithDescription("List Categories that are not tagged with a GPS position")
            .RequireAuthorization(AuthorizationPolicies.MediaReader);

        group
            .MapGet("/updates/{date}", GetCategoryUpdates)
            .WithName("category-updates")
            .WithSummary("Category Updates")
            .WithDescription("Get category updates after a specified date/time")
            .RequireAuthorization(AuthorizationPolicies.MediaReader);

        group
            .MapGet("/search", SearchCategories)
            .WithName("category-search")
            .WithSummary("Category Search")
            .WithDescription("Search for categories")
            .RequireAuthorization(AuthorizationPolicies.MediaReader);

        group
            .MapPost("/", CreateCategory)
            .WithName("category-create")
            .WithSummary("Create Category")
            .WithDescription("Makes an empty category, seen by you and the admins until it is shared. Needs category:create")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapGet("/managed", GetManagedCategories)
            .WithName("categories-managed")
            .WithSummary("Managed Categories")
            .WithDescription("Your own categories, including those with no photos, and for an admin every draft")
            .RequireAuthorization(AuthorizationPolicies.MediaReader);

        group
            .MapGet("/managed/{id:guid}", GetManagedCategory)
            .WithName("category-managed")
            .WithSummary("One Category You Look After")
            .WithDescription("A category you may change, or choose who sees")
            .RequireAuthorization(AuthorizationPolicies.MediaReader);

        group
            .MapPut("/{id:guid}", UpdateCategory)
            .WithName("category-update")
            .WithSummary("Update Category")
            .WithDescription("Changes the name and date of a category you own, or of one in the library with category:edit")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapGet("/{id}", GetCategory)
            .WithName("category")
            .WithSummary("Category")
            .WithDescription("Get single category")
            .RequireAuthorization(AuthorizationPolicies.MediaReader);

        group
            .MapPut("/{id}/favorite", FavoriteCategory)
            .WithName("category-favorite")
            .WithSummary("Favorite Category")
            .WithDescription("Sets whether this category is a favorite")
            .RequireAuthorization(AuthorizationPolicies.MediaReader);

        group
            .MapPut("/{id}/teaser", SetCategoryTeaser)
            .WithName("category-set-teaser")
            .WithSummary("Set Category Teaser")
            .WithDescription("Set category teaser")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapGet("/{id}/media", GetCategoryMedia)
            .WithName("category-media")
            .WithSummary("Category Media")
            .WithDescription("Get media for single category")
            .RequireAuthorization(AuthorizationPolicies.MediaReader);

        group
            .MapGet("/{id}/gps", GetCategoryMediaGps)
            .WithName("category-media-gps")
            .WithSummary("Category Media GPS")
            .WithDescription("Get GPS for media in a specific category")
            .RequireAuthorization(AuthorizationPolicies.MediaReader);

        // the restricted media in a category, beside the gps call it mirrors: a
        // client fetches it alongside the category's media and joins on mediaId
        // to badge or filter restricted photos.  only restricted media are listed,
        // and for an admin, including any they cannot see themselves.
        //
        // needs category:share, unlike gps - which photos are hidden from which groups is not
        // a reader's to know - and under the write scope with the rest of
        // restriction management.  see docs/media-restrictions.md
        // who may see a category - the first api over media.category_group.
        // for its owner, or with category:share, which the database enforces, under the write scope with
        // the rest of group management.  an admin can always see and fix them, even for
        // a category hidden from them.
        group
            .MapGet("/{id}/groups", GetCategoryGroups)
            .WithName("get-category-groups")
            .WithSummary("Get Category Groups")
            .WithDescription("The groups this category is granted to")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapPut("/{id}/groups", SetCategoryGroups)
            .WithName("set-category-groups")
            .WithSummary("Set Category Groups")
            .WithDescription("Grant this category to exactly the given groups, replacing the ones it had")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapGet("/{id}/restrictions", GetCategoryRestrictions)
            .WithName("category-media-restrictions")
            .WithSummary("Category Media Restrictions")
            .WithDescription("The restricted media in a category, with their groups and whether you can see each")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapGet("/{id}/download", DownloadCategoryMedia)
            .WithName("category-download-media")
            .WithSummary("Download Category Media to Zip file")
            .WithDescription("Download full set of high resolution images for category")
            .RequireAuthorization(AuthorizationPolicies.MediaReader);

        return group;
    }

    static async Task<Results<Ok<IEnumerable<short>>, ForbidHttpResult>> GetCategoryYears(
        ICategoryRepository repo,
        ClaimsPrincipal user,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        return userId != null
            ? TypedResults.Ok(await repo.GetCategoryYears(userId.Value, token))
            : TypedResults.Ok(Array.Empty<short>().AsEnumerable());
    }

    static async Task<Results<Ok<IEnumerable<Category>>, ForbidHttpResult>> GetCategories(
        ICategoryRepository repo,
        ClaimsPrincipal user,
        HttpRequest request,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        return userId != null
            ? TypedResults.Ok(await repo.GetCategories(userId.Value, request.GetBaseUrl(), token: token))
            : TypedResults.Ok(Array.Empty<Category>().AsEnumerable());
    }

    static async Task<Results<Ok<IEnumerable<Category>>, ForbidHttpResult>> GetCategoriesForYear(
        ICategoryRepository repo,
        ClaimsPrincipal user,
        HttpRequest request,
        [FromRoute] short year,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        return userId != null
            ? TypedResults.Ok(await repo.GetCategories(userId.Value, request.GetBaseUrl(), year, token))
            : TypedResults.Ok(Array.Empty<Category>().AsEnumerable());
    }

    static async Task<Results<Ok<IEnumerable<Category>>, ForbidHttpResult>> GetCategoryUpdates(
        ICategoryRepository repo,
        ClaimsPrincipal user,
        HttpRequest request,
        [FromRoute] DateTime date,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        return userId != null
            ? TypedResults.Ok(await repo.GetCategoryUpdates(userId.Value, Instant.FromDateTimeUtc(date.ToUniversalTime()), request.GetBaseUrl(), token))
            : TypedResults.Ok(Array.Empty<Category>().AsEnumerable());
    }

    static async Task<Results<Ok<SearchResult<Category>>, BadRequest<string>, ForbidHttpResult>> SearchCategories(
        ICategoryRepository repo,
        ClaimsPrincipal user,
        HttpRequest request,
        [FromQuery] string s,
        CancellationToken token,
        [FromQuery] int o = 0,
        [FromQuery] bool f = false,
        [FromQuery] string? t = null
    )
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return TypedResults.BadRequest("Search term cannot be empty.");
        }

        if (ListingParameters.Validate(o, t) is { } problem)
        {
            return TypedResults.BadRequest(problem);
        }

        var userId = user.GetMediaUserId();

        return userId != null
            ? TypedResults.Ok(await repo.Search(userId.Value, request.GetBaseUrl(), s, o, SEARCH_LIMIT, f, t, token))
            : TypedResults.Ok(new SearchResult<Category>([], false, 0));
    }

    static async Task<Results<Ok<IEnumerable<Guid>>, BadRequest<string>, ForbidHttpResult>> GetCategoriesWithoutGps(
        ICategoryRepository repo,
        ClaimsPrincipal user,
        HttpRequest request,
        [FromRoute] short year,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        return userId != null
            ? TypedResults.Ok(await repo.GetCategoriesWithoutGps(userId.Value, year, token))
            : TypedResults.Ok(Array.Empty<Guid>().AsEnumerable());
    }

    static async Task<Results<Ok<Category>, NotFound, ForbidHttpResult>> GetCategory(
        ICategoryRepository repo,
        ClaimsPrincipal user,
        HttpRequest request,
        [FromRoute] Guid id,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        if (userId == null)
        {
            return TypedResults.NotFound();
        }

        var category = await repo.GetCategory(userId.Value, id, request.GetBaseUrl(), token);

        return category != null
            ? TypedResults.Ok(category)
            : TypedResults.NotFound();
    }

    static async Task<Results<Ok<Category>, NotFound, ForbidHttpResult>> FavoriteCategory(
        ICategoryRepository repo,
        ClaimsPrincipal user,
        HttpRequest request,
        [FromRoute] Guid id,
        [FromBody] FavoriteRequest favRequest,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        if (userId == null)
        {
            return TypedResults.NotFound();
        }

        var success = await repo.SetIsFavorite(userId.Value, id, favRequest.IsFavorite, token);

        return success
            ? TypedResults.Ok(await repo.GetCategory(userId.Value, id, request.GetBaseUrl(), token))
            : TypedResults.NotFound();
    }

    static async Task<Results<Ok<Guid>, BadRequest<string>, ForbidHttpResult>> CreateCategory(
        ICategoryRepository repo,
        ClaimsPrincipal user,
        [FromBody] CreateCategoryRequest request,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        if (userId == null)
        {
            return TypedResults.Forbid();
        }

        if (ValidateName(request.Name) is { } problem)
        {
            return TypedResults.BadRequest(problem);
        }

        var id = await repo.CreateCategory(userId.Value, request.Name, request.EffectiveDate, request.InLibrary, token);

        return id != null
            ? TypedResults.Ok(id.Value)
            : TypedResults.Forbid();
    }

    static async Task<Results<Ok<IReadOnlyList<ManagedCategory>>, ForbidHttpResult>> GetManagedCategories(
        ICategoryRepository repo,
        ClaimsPrincipal user,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        return userId != null
            ? TypedResults.Ok(await repo.GetManagedCategories(userId.Value, token))
            : TypedResults.Forbid();
    }

    static async Task<Results<Ok<ManagedCategory>, NotFound>> GetManagedCategory(
        ICategoryRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        CancellationToken token
    ) =>
        user.GetMediaUserId() is { } userId && await repo.GetManagedCategory(userId, id, token) is { } category
            ? TypedResults.Ok(category)
            : TypedResults.NotFound();

    static async Task<Results<NoContent, NotFound, BadRequest<string>, ForbidHttpResult>> UpdateCategory(
        ICategoryRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        [FromBody] UpdateCategoryRequest request,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        if (userId == null)
        {
            return TypedResults.Forbid();
        }

        if (ValidateName(request.Name) is { } problem)
        {
            return TypedResults.BadRequest(problem);
        }

        return await repo.UpdateCategory(userId.Value, id, request.Name, request.EffectiveDate, token)
            ? TypedResults.NoContent()
            : TypedResults.NotFound();
    }

    static string? ValidateName(string? name) =>
        name switch
        {
            _ when string.IsNullOrWhiteSpace(name) => "A category needs a name.",
            { Length: > MAX_NAME_LENGTH } => $"A category name may be at most {MAX_NAME_LENGTH} characters; received {name.Length}.",
            _ => null
        };

    static async Task<Results<Ok<Category>, NotFound, BadRequest<string>, ForbidHttpResult>> SetCategoryTeaser(
        ICategoryRepository repo,
        ClaimsPrincipal user,
        HttpRequest request,
        [FromRoute] Guid id,
        [FromBody] CategoryTeaserRequest teaserRequest,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        if (userId == null)
        {
            return TypedResults.NotFound();
        }

        var outcome = await repo.SetTeaserMedia(userId.Value, id, teaserRequest.MediaId, token);

        return outcome switch
        {
            CategoryTeaserOutcome.Ok =>
                TypedResults.Ok(await repo.GetCategory(userId.Value, id, request.GetBaseUrl(), token)),
            CategoryTeaserOutcome.MediaRestricted =>
                TypedResults.BadRequest("That media is restricted to fewer groups than the category, so it cannot be the teaser everyone sees."),
            _ => TypedResults.NotFound()
        };
    }

    static async Task<Results<Ok<IEnumerable<Media>>, ForbidHttpResult>> GetCategoryMedia(
        ICategoryRepository repo,
        ClaimsPrincipal user,
        HttpRequest request,
        [FromRoute] Guid id,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        return userId != null
            ? TypedResults.Ok(await repo.GetCategoryMedia(userId.Value, request.GetBaseUrl(), id, token))
            : TypedResults.Ok(Array.Empty<Media>().AsEnumerable());
    }

    static async Task<Results<Ok<IReadOnlyList<Guid>>, NotFound, ForbidHttpResult>> GetCategoryGroups(
        ICategoryRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        if (userId == null)
        {
            return TypedResults.NotFound();
        }

        var result = await repo.GetCategoryGroups(userId.Value, id, token);

        return result.Outcome switch
        {
            CategoryGroupsOutcome.Ok => TypedResults.Ok(result.Groups),
            CategoryGroupsOutcome.NotAllowed => TypedResults.Forbid(),
            _ => TypedResults.NotFound()
        };
    }

    static async Task<Results<Ok<IReadOnlyList<Guid>>, NotFound, BadRequest<IReadOnlyList<CategoryGroupsProblem>>, ForbidHttpResult>> SetCategoryGroups(
        ICategoryRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        [FromBody] CategoryGroupsRequest request,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        if (userId == null)
        {
            return TypedResults.NotFound();
        }

        var result = await repo.SetCategoryGroups(userId.Value, id, request.Groups ?? [], token);

        switch (result.Outcome)
        {
            case CategoryGroupsOutcome.NotAllowed:
                return TypedResults.Forbid();

            case CategoryGroupsOutcome.NotFound:
                return TypedResults.NotFound();

            case CategoryGroupsOutcome.Invalid:
                return TypedResults.BadRequest(result.Problems);
        }

        // read back rather than echoing the request, so the client sees the groups
        // as stored - names deduplicated and in a stable order
        return TypedResults.Ok((await repo.GetCategoryGroups(userId.Value, id, token)).Groups);
    }

    static async Task<Results<Ok<IReadOnlyList<RestrictedMedia>>, NotFound, ForbidHttpResult>> GetCategoryRestrictions(
        IMediaRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        if (userId == null)
        {
            return TypedResults.NotFound();
        }

        var restricted = await repo.GetRestrictedMedia(userId.Value, id, token);

        return restricted == null
            ? TypedResults.Forbid()
            : TypedResults.Ok(restricted);
    }

    static async Task<Results<Ok<IEnumerable<Gps>>, ForbidHttpResult>> GetCategoryMediaGps(
        ICategoryRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        return userId != null
            ? TypedResults.Ok(await repo.GetCategoryMediaGps(userId.Value, id, token))
            : TypedResults.Ok(Array.Empty<Gps>().AsEnumerable());
    }

    static async Task<IResult> DownloadCategoryMedia(
        ICategoryRepository repo,
        IZipFileWriter zipWriter,
        ClaimsPrincipal user,
        HttpResponse response,
        [FromRoute] Guid id,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        if (userId == null)
        {
            return TypedResults.NotFound();
        }

        // what this caller may download *now*, asked on every request.  this is the
        // access check, and it has to come before any zip on disk is considered: a
        // cached zip used to be served on its name alone, so a caller who lost
        // access to the category - or to media in it - could keep downloading the
        // archive built while they had it, for as long as the cleaner left it there
        // (300 minutes in production).
        var filesToInclude = await DownloadableFiles(repo, userId.Value, id, token);

        if (filesToInclude.Length == 0)
        {
            return TypedResults.NotFound();
        }

        // named for its content as well as its owner, so the cache can only ever
        // hand back an archive of exactly the files above.  when what the caller may
        // see changes, the name changes with it and a fresh archive is built; the
        // superseded one is never served again and ages out through the cleaner.
        var filename = $"{userId}-{id}-{ContentKey(filesToInclude)}.zip";
        var zipFile = await zipWriter.GetZipFileIfExists(filename);

        if (zipFile == null)
        {
            var build = await zipWriter.WriteZipFile(userId.Value, filename, filesToInclude, token);

            if (build.File == null)
            {
                response.Headers.RetryAfter = Math.Ceiling(build.RetryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);

                return build.Refusal == ZipBuildRefusal.UserRateLimited
                    ? TypedResults.StatusCode(StatusCodes.Status429TooManyRequests)
                    : TypedResults.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            zipFile = build.File;
        }

        if (!zipFile.Exists)
        {
            return TypedResults.NotFound();
        }

        return Results.File(
                zipFile.FullName,
                System.Net.Mime.MediaTypeNames.Application.Zip,
                "maw-media-files.zip"
            );
    }

    static async Task<string[]> DownloadableFiles(
        ICategoryRepository repo,
        Guid userId,
        Guid categoryId,
        CancellationToken token
    )
    {
        var media = await repo.GetCategoryMedia(userId, string.Empty, categoryId, token);

        return media
            .SelectMany(m => BestFiles([.. m.Files]))
            .Select(f => f.Path)
            .ToArray();
    }

    // in full, or as large as there is while that is still being made: a smaller one is missed less
    // than one that is not there, which nobody would be told.  none of a video that does not play yet
    public static IEnumerable<MediaFile> BestFiles(IReadOnlyList<MediaFile> files)
    {
        var full = files.Where(f => string.Equals(SCALE_FULL, f.Scale, StringComparison.OrdinalIgnoreCase)).ToList();

        return full.Count > 0
            ? full
            : files
                .Where(f => f.Type != "video-poster" && _smallToLarge.Contains(f.Scale))
                .OrderByDescending(f => _smallToLarge.IndexOf(f.Scale))
                .Take(1);
    }

    // a short, stable fingerprint of the set of files - order independent, so the
    // same set always names the same archive
    static string ContentKey(IEnumerable<string> paths) =>
        Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', paths.Order(StringComparer.Ordinal))))
        )[..16];

}
