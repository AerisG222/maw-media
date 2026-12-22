using System.Security.Claims;
using MawMedia.Authorization.Claims;
using MawMedia.Models.FaceRecognition;
using MawMedia.Routes.Extensions;
using MawMedia.Services;
using MawMedia.Services.Abstractions;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace MawMedia.Routes;

public static class FaceRoutes
{
    // faces are the volume driver: the largest cluster upstream holds roughly
    // 40,000 of them, and a face serialises to a couple of hundred bytes, so an
    // unbounded batch would arrive as a multi megabyte body that is then
    // deserialised and re-serialised as jsonb.  1,000 keeps a request small
    // enough that a retry costs nothing.
    public const int MAX_FACES = 1000;
    public const int MAX_DELETIONS = 1000;

    // a face crop is a thumbnail; anything larger is a mistake upstream
    public const int MAX_IMAGE_BYTES = 2 * 1024 * 1024;

    public static RouteGroupBuilder MapFaceRoutes(this RouteGroupBuilder group)
    {
        group
            .MapPost("/sync", SyncFaces)
            .WithName("faces-sync")
            .WithSummary("Sync Faces")
            .WithDescription("Publishes a batch of detected faces from the recognition pipeline")
            .RequireAuthorization(AuthorizationPolicies.FaceRecognitionPublisher);

        group
            .MapPost("/deletions", DeleteFaces)
            .WithName("faces-deletions")
            .WithSummary("Delete Faces")
            .WithDescription("Removes faces that no longer exist in the recognition pipeline")
            .RequireAuthorization(AuthorizationPolicies.FaceRecognitionPublisher);

        // the cropped image is produced by maw-media-ai and stored verbatim.
        // keeping the crop upstream is deliberate: it avoids an imaging
        // dependency here, and the pipeline already has the original open when
        // it picks a preferred face.
        group
            .MapPut("/{id:guid}/image", PutImage)
            .WithName("faces-put-image")
            .WithSummary("Publish Face Image")
            .WithDescription("Stores the cropped image for a face, replacing any existing one")
            .RequireAuthorization(AuthorizationPolicies.FaceRecognitionPublisher);

        // there is deliberately no GET counterpart here.  the published crop is
        // served as a static file under Constants.FaceAssetBaseUrl, where the
        // static file middleware can answer a conditional GET with 304 - the
        // picker asks for hundreds of these at once, and an api route would have
        // resent every body every time.

        return group;
    }

    static async Task<Results<NoContent, BadRequest<string>, NotFound, ForbidHttpResult>> PutImage(
        ClaimsPrincipal user,
        IFaceRepository repo,
        IFaceImageStore store,
        HttpRequest request,
        [FromRoute] Guid id,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        if (userId == null)
        {
            return TypedResults.Forbid();
        }

        if (!string.Equals(request.ContentType, FaceImageStore.CONTENT_TYPE, StringComparison.OrdinalIgnoreCase))
        {
            return TypedResults.BadRequest($"Content-Type must be {FaceImageStore.CONTENT_TYPE}.");
        }

        if (request.ContentLength is null or 0)
        {
            return TypedResults.BadRequest("A Content-Length is required and must be greater than zero.");
        }

        if (request.ContentLength > MAX_IMAGE_BYTES)
        {
            return TypedResults.BadRequest($"An image may be at most {MAX_IMAGE_BYTES} bytes.");
        }

        // refuse an id that was never published, so a typo cannot leave an
        // orphan file in a directory nothing enumerates
        if (!await repo.FaceExists(userId.Value, id, token))
        {
            return TypedResults.NotFound();
        }

        await store.Save(id, request.Body, token);

        return TypedResults.NoContent();
    }

    static async Task<Results<Ok<IEnumerable<FaceSyncResult>>, BadRequest<string>, ForbidHttpResult>> SyncFaces(
        ClaimsPrincipal user,
        IFaceRepository repo,
        [FromBody] FaceSync[] faces,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        if (userId == null)
        {
            return TypedResults.Forbid();
        }

        if (faces.Length > MAX_FACES)
        {
            return TypedResults.BadRequest($"A batch may contain at most {MAX_FACES} faces; received {faces.Length}.");
        }

        return (await repo.SyncFaces(userId.Value, faces, token)).ToHttpResult();
    }

    static async Task<Results<Ok<IEnumerable<FaceSyncResult>>, BadRequest<string>, ForbidHttpResult>> DeleteFaces(
        ClaimsPrincipal user,
        IFaceRepository repo,
        IFaceImageStore store,
        ILoggerFactory loggerFactory,
        [FromBody] Guid[] faceIds,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        if (userId == null)
        {
            return TypedResults.Forbid();
        }

        if (faceIds.Length > MAX_DELETIONS)
        {
            return TypedResults.BadRequest($"A batch may contain at most {MAX_DELETIONS} ids; received {faceIds.Length}.");
        }

        var results = (await repo.DeleteFaces(userId.Value, faceIds, token)).ToList();

        // the crops go with the rows, and after them: a face still listed must never
        // be missing its image.  a face that was not here is included, so sending a
        // deletion again removes a crop the first attempt left behind.
        //
        // a crop that cannot be removed does not fail the request - the rows are
        // already gone, and nobody is served a crop whose face is
        foreach (var result in results)
        {
            if (result is not { Outcome: "deleted" or "not_found", EntityId: { } faceId })
            {
                continue;
            }

            try
            {
                store.Delete(faceId);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                loggerFactory.CreateLogger(nameof(FaceRoutes)).LogError(ex, "Unable to delete the image of deleted face {Face}.", faceId);
            }
        }

        return results.ToHttpResult();
    }
}
