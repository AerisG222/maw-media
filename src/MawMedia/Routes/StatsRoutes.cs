using System.Security.Claims;
using MawMedia.Authorization.Claims;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace MawMedia.Routes;

public static class StatRoutes
{
    public static RouteGroupBuilder MapStatRoutes(this RouteGroupBuilder group)
    {
        group
            .MapGet("/", GetStats)
            .WithName("stats-overall")
            .WithSummary("Overall Stats")
            .WithDescription("Get overall stats by year")
            .RequireAuthorization(AuthorizationPolicies.StatsReader);

        group
            .MapGet("/{year}", GetStatsForYear)
            .WithName("stats-for-year")
            .WithSummary("Stats for Year")
            .WithDescription("Get category stats for year")
            .RequireAuthorization(AuthorizationPolicies.StatsReader);

        group
            .MapGet("/admin", GetAdminSummary)
            .WithName("stats-admin")
            .WithSummary("Admin Summary")
            .WithDescription("The state of the data: library, file and database sizes, and how much is still waiting to be reverse geocoded, corrected or looked up for landmarks. Counted live. Admin only.")
            .RequireAuthorization(AuthorizationPolicies.StatsReader);

        group
            .MapGet("/gps-overrides", GetGpsOverrideReview)
            .WithName("stats-gps-overrides")
            .WithSummary("GPS Override Review")
            .WithDescription("Categories where an override replaced a location the files recorded, and how far it moved them - the furthest first. Needs gps:edit.")
            .RequireAuthorization(AuthorizationPolicies.StatsReader);

        return group;
    }

    static async Task<Results<Ok<IEnumerable<YearStat>>, ForbidHttpResult>> GetStats(
        IStatRepository repo,
        ClaimsPrincipal user,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        return userId != null
            ? TypedResults.Ok(await repo.GetStats(userId.Value, token))
            : TypedResults.Ok(Array.Empty<YearStat>().AsEnumerable());
    }

    static async Task<Results<Ok<AdminSummary>, ForbidHttpResult>> GetAdminSummary(
        IStatRepository repo,
        ClaimsPrincipal user,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        // the function decides who is an admin; null is its refusal
        var summary = userId != null
            ? await repo.GetAdminSummary(userId.Value, token)
            : null;

        return summary != null
            ? TypedResults.Ok(summary)
            : TypedResults.Forbid();
    }

    static async Task<Results<Ok<IReadOnlyList<GpsOverrideReview>>, ForbidHttpResult>> GetGpsOverrideReview(
        IStatRepository repo,
        ClaimsPrincipal user,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        var review = userId != null
            ? await repo.GetGpsOverrideReview(userId.Value, token)
            : null;

        return review != null
            ? TypedResults.Ok(review)
            : TypedResults.Forbid();
    }

    static async Task<Results<Ok<IEnumerable<CategoryStat>>, ForbidHttpResult>> GetStatsForYear(
        IStatRepository repo,
        ClaimsPrincipal user,
        [FromRoute] short year,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        return userId != null
            ? TypedResults.Ok(await repo.GetStatsForYear(userId.Value, year, token))
            : TypedResults.Ok(Array.Empty<CategoryStat>().AsEnumerable());
    }
}
