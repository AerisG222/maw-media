using System.Security.Claims;
using System.Text.RegularExpressions;
using MawMedia.Authorization.Claims;
using MawMedia.Models;
using MawMedia.Services;
using MawMedia.Services.Abstractions;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Hybrid;

namespace MawMedia.Routes;

public static partial class LandmarkRoutes
{
    // a week: an encyclopedia overview does not change faster than that, and
    // readers' clicks stay off wikipedia - see docs/landmarks.md, "Api"
    static readonly HybridCacheEntryOptions SummaryCacheOptions = new()
    {
        Expiration = TimeSpan.FromDays(7),
        LocalCacheExpiration = TimeSpan.FromDays(7)
    };

    // a wikidata item id.  checked here rather than as a route constraint:
    // the slim builder leaves regex constraints out
    [GeneratedRegex("^Q[0-9]+$")]
    private static partial Regex LandmarkId();

    public static RouteGroupBuilder MapLandmarkRoutes(this RouteGroupBuilder group)
    {
        group
            .MapGet("/{id}/summary", GetSummary)
            .WithName("landmark-summary")
            .WithSummary("Landmark Summary")
            .WithDescription("The wikipedia overview of a landmark: title, short description, opening extract, a thumbnail on wikimedia and the article url. Not found unless the landmark is listed on a media the caller can see.")
            .RequireAuthorization(AuthorizationPolicies.MediaReader);

        return group;
    }

    static async Task<Results<Ok<LandmarkSummary>, NotFound, StatusCodeHttpResult>> GetSummary(
        ILandmarkRepository repo,
        IWikipediaSummaryClient wikipedia,
        HybridCache cache,
        ILoggerFactory loggerFactory,
        ClaimsPrincipal user,
        [FromRoute] string id,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        if (userId == null || !LandmarkId().IsMatch(id))
        {
            return TypedResults.NotFound();
        }

        // access first, and every time - the cache below is shared by everyone.
        // the title comes from the database, never the request, so this cannot
        // be used to fetch arbitrary pages
        var title = await repo.GetLandmarkTitle(userId.Value, id, token);

        if (title == null)
        {
            return TypedResults.NotFound();
        }

        LandmarkSummary? summary;

        try
        {
            // an article wikipedia does not have is cached as null like any other
            // answer; a failure is not cached at all, so the next click retries
            summary = await cache.GetOrCreateAsync(
                CacheKeyBuilder.LandmarkSummary(id),
                (wikipedia, title),
                static (state, ct) => new ValueTask<LandmarkSummary?>(state.wikipedia.GetSummary(state.title, ct)),
                SummaryCacheOptions,
                cancellationToken: token
            );
        }
        catch (Exception ex) when ((ex is HttpRequestException or TaskCanceledException) && !token.IsCancellationRequested)
        {
            loggerFactory.CreateLogger(nameof(LandmarkRoutes)).LogWarning(ex, "Unable to fetch the wikipedia summary for {Landmark}.", id);

            return TypedResults.StatusCode(StatusCodes.Status502BadGateway);
        }

        return summary != null
            ? TypedResults.Ok(summary)
            : TypedResults.NotFound();
    }
}
