using MawMedia.Extensions;
using MawMedia.Models;
using MawMedia.Routes.Extensions;
using MawMedia.Services;
using MawMedia.Services.Abstractions;
using MawMedia.ViewModels;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace MawMedia.Routes;

// what somebody with a view only link can do, which is look.  these are the only routes that
// show photos without a sign-in.  see docs/content-management.md, section 4.9
//
// only the cookie from opening the link counts here, and it counts nowhere else.  who is signed
// in makes no difference, so an owner trying their link sees what everybody else will.
public static class SharedRoutes
{
    // far longer than any token there is
    const int MaxTokenLength = 200;

    static readonly FileExtensionContentTypeProvider _contentTypes = new();

    public static RouteGroupBuilder MapSharedRoutes(this RouteGroupBuilder group)
    {
        group
            .AllowAnonymous()
            .AddEndpointFilter(async (ctx, next) =>
            {
                ctx.HttpContext.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";

                return await next(ctx);
            });

        group
            .MapPost("/", Open)
            .WithName("shared-open")
            .WithSummary("Open a View Only Link")
            .WithDescription("Trades the token of a link for a short lived cookie that can only look at what it shows");

        group
            .MapGet("/{id:guid}", GetCategory)
            .WithName("shared-category")
            .WithSummary("What a View Only Link Shows")
            .WithDescription("The category's name and date, and its photos and videos");

        group
            .MapGet("/{id:guid}/files/{fileId:guid}", GetFile)
            .WithName("shared-file")
            .WithSummary("A Photo or Video in a View Only Link");

        return group;
    }

    static async Task<Results<Ok<SharedSession>, ProblemHttpResult>> Open(
        ISharedRepository repo,
        HttpContext ctx,
        [FromBody] SharedTokenRequest request,
        CancellationToken token
    )
    {
        ctx.Response.Headers.CacheControl = "no-store";

        var link = string.IsNullOrEmpty(request.Token) || request.Token.Length > MaxTokenLength
            ? null
            : await repo.Open(request.Token, token);

        if (link == null)
        {
            return StoppedWorking();
        }

        var lasts = ctx.StartSharedSession(link.Id, LinkPath(ctx.Request, link.Id), link.Expires?.ToDateTimeOffset());

        return TypedResults.Ok(new SharedSession(link.Id, (int)lasts.TotalSeconds));
    }

    static async Task<Results<Ok<SharedCategory>, ProblemHttpResult>> GetCategory(
        ISharedRepository repo,
        HttpContext ctx,
        [FromRoute] Guid id,
        CancellationToken token
    )
    {
        ctx.Response.Headers.CacheControl = "no-store";

        if (!ctx.HasSharedSession(id))
        {
            return NotOpened();
        }

        var category = await repo.GetCategory(id, $"{ctx.Request.GetBaseUrl().TrimEnd('/')}{ctx.Request.Path.Value!.TrimEnd('/')}/files", token);

        return category == null
            ? StoppedWorking()
            : TypedResults.Ok(category);
    }

    static async Task<Results<PhysicalFileHttpResult, ProblemHttpResult>> GetFile(
        ISharedRepository repo,
        IOptions<AssetConfig> assets,
        HttpContext ctx,
        [FromRoute] Guid id,
        [FromRoute] Guid fileId,
        CancellationToken token
    )
    {
        ctx.Response.Headers.CacheControl = "no-store";

        if (!ctx.HasSharedSession(id))
        {
            return NotOpened();
        }

        var path = await repo.GetFilePath(id, fileId, token);

        if (path == null)
        {
            return StoppedWorking();
        }

        var file = Path.GetFullPath(AssetPathBuilder.ToRelativeFilePath(path), Path.GetFullPath(assets.Value.RootDirectory));

        if (!File.Exists(file) || !_contentTypes.TryGetContentType(file, out var contentType))
        {
            return StoppedWorking();
        }

        // private, as with /assets, and for no longer than the cookie: what a browser has kept it
        // goes on showing after the link is turned off.  why it varies is in
        // AssetSessionExtensions
        ctx.Response.Headers.CacheControl = "private, max-age=3600";
        ctx.Response.Headers.Append(HeaderNames.Vary, HeaderNames.Origin);

        // in parts when asked, which a video needs
        return TypedResults.PhysicalFile(file, contentType, enableRangeProcessing: true);
    }

    static string LinkPath(HttpRequest request, Guid id) => $"{request.PathBase}{request.Path.Value!.TrimEnd('/')}/{id}";

    // the page still has the token, so it can open the link again
    static ProblemHttpResult NotOpened() =>
        TypedResults.Problem("Open the link first.", statusCode: StatusCodes.Status401Unauthorized);

    static ProblemHttpResult StoppedWorking() =>
        TypedResults.Problem("This link no longer works.", statusCode: StatusCodes.Status404NotFound);
}
