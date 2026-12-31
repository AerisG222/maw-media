using System.Security.Claims;
using MawMedia.Authorization.Claims;
using MawMedia.Models;
using MawMedia.Services;
using MawMedia.Services.Abstractions;
using MawMedia.ViewModels;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using static MawMedia.Routes.AccessAnswers;

namespace MawMedia.Routes;

// sending files to a category: see docs/content-management.md, section 5.1.
//
// ask what to do with each, make an upload for those to send, and put the chunks one after another.
// after a broken connection, getting the upload says where to carry on.
public static class ChunkedUploadRoutes
{
    public const int MAX_FILES = 1_000;
    const int SHA256_HEX_LENGTH = 64;

    public static RouteGroupBuilder MapChunkedUploadRoutes(this RouteGroupBuilder group)
    {
        group
            .MapGet("/", GetOverview)
            .WithName("uploads")
            .WithSummary("Your Uploads")
            .WithDescription("What you uploaded that is not a photo or video yet, and how much more you may")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapPost("/find", Find)
            .WithName("find-uploads")
            .WithSummary("Find Files You Uploaded")
            .WithDescription("Says for each file whether to send it, carry on with it, or that you have it already")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapPost("/", Create)
            .WithName("create-upload")
            .WithSummary("Start an Upload")
            .WithDescription("Makes room for one file, which is then sent in chunks")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapGet("/{id:guid}", Get)
            .WithName("get-upload")
            .WithSummary("One Upload")
            .WithDescription("How much of a file has arrived, or what became of it")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapPut("/{id:guid}/content", Append)
            .WithName("append-upload")
            .WithSummary("Send a Chunk")
            .WithDescription("Adds the body to the file, at the offset where it ends. If it does not end there, says where it does")
            .Accepts<byte[]>("application/octet-stream")
            .WithMetadata(new RequestSizeLimitAttribute(UploadRepository.CHUNK_BYTES))
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapPost("/{id:guid}/copy", Copy)
            .WithName("copy-upload")
            .WithSummary("Copy to Another Category")
            .WithDescription("Adds a file you uploaded to another category as well, without sending it again")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapGet("/{id:guid}/original", GetOriginal)
            .WithName("get-upload-original")
            .WithSummary("Download the Original")
            .WithDescription("The file as it was sent, under the name it had")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapDelete("/{id:guid}", Delete)
            .WithName("delete-upload")
            .WithSummary("Throw Away an Upload")
            .WithDescription("Deletes a file, whole or not, that is not a photo or video yet")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        return group;
    }

    static async Task<Ok<UploadOverview>> GetOverview(
        IUploadRepository repo,
        ClaimsPrincipal user,
        CancellationToken token
    ) => TypedResults.Ok(await repo.GetOverview(Caller(user), token));

    static async Task<Results<Ok<IReadOnlyList<UploadMatch>>, ProblemHttpResult>> Find(
        IUploadRepository repo,
        ClaimsPrincipal user,
        [FromBody] FindUploadsRequest request,
        CancellationToken token
    )
    {
        if (request.Files is not { Length: > 0 and <= MAX_FILES } files)
        {
            return Invalid($"Between 1 and {MAX_FILES} files can be asked about at once.");
        }

        if (files.Any(f => f?.Sha256 is { } hash && !(hash.Length == SHA256_HEX_LENGTH && hash.All(char.IsAsciiHexDigit))))
        {
            return Invalid("A hash has to be a sha-256, in hex.");
        }

        // as the names are kept, or they would not be found
        var cleaned = files.Select(f => f with { Name = UploadName.Clean(f.Name) ?? "" }).ToList();

        return TypedResults.Ok(await repo.Find(Caller(user), request.CategoryId, cleaned, token));
    }

    static async Task<Results<Created<Upload>, ProblemHttpResult>> Create(
        IUploadRepository repo,
        IOptions<UploadConfig> config,
        ClaimsPrincipal user,
        HttpRequest http,
        [FromBody] CreateUploadRequest request,
        CancellationToken token
    )
    {
        if (UploadName.Clean(request.FileName) is not { } name)
        {
            return Invalid($"A file needs a name of at most {UploadName.MAX_LENGTH} characters.");
        }

        if (!UploadName.IsSupported(name))
        {
            return Invalid($"Only these can be uploaded: {string.Join(", ", UploadName.Extensions.Select(e => e[1..]))}.");
        }

        if (request.FileSize <= 0)
        {
            return Invalid("This file is empty.");
        }

        if (request.FileSize > config.Value.MaxFileBytes)
        {
            return TypedResults.Problem(
                $"A file may be at most {config.Value.MaxFileBytes / 1_000_000_000} GB.",
                statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        if (!repo.HasRoomFor(request.FileSize))
        {
            return DiskIsFull();
        }

        var (outcome, upload) = await repo.Create(Caller(user), request.CategoryId, name, request.FileSize, request.FileModified, token);

        return upload != null
            ? TypedResults.Created($"{http.Path.Value?.TrimEnd('/')}/{upload.Id}", upload)
            : RefuseUpload(outcome);
    }

    static async Task<Results<Ok<Upload>, NotFound>> Get(
        IUploadRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        CancellationToken token
    ) =>
        await repo.Get(Caller(user), id, token) is { } upload
            ? TypedResults.Ok(upload)
            : TypedResults.NotFound();

    static async Task<Results<Ok<UploadProgress>, Conflict<UploadProgress>, NotFound, ProblemHttpResult>> Append(
        IUploadRepository repo,
        ClaimsPrincipal user,
        HttpRequest request,
        [FromRoute] Guid id,
        [FromQuery] long offset,
        CancellationToken token
    )
    {
        if (request.ContentLength is not { } length)
        {
            return TypedResults.Problem("The length of the chunk has to be given.", statusCode: StatusCodes.Status411LengthRequired);
        }

        // kestrel sees to this too, by the limit on the route, but not where something else is the host
        if (length > UploadRepository.CHUNK_BYTES)
        {
            return TypedResults.Problem(
                $"A chunk may be at most {UploadRepository.CHUNK_BYTES} bytes.",
                statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        // asked again for each, as others are uploading too
        if (!repo.HasRoomFor(length))
        {
            return DiskIsFull();
        }

        var (outcome, progress) = await repo.Append(Caller(user), id, offset, length, request.Body, token);

        return outcome switch
        {
            AppendOutcome.Added => TypedResults.Ok(progress!),
            AppendOutcome.OutOfPlace => TypedResults.Conflict(progress!),
            AppendOutcome.TooMuch => Invalid("This is more than the file was said to have."),
            _ => TypedResults.NotFound()
        };
    }

    static async Task<Results<Created<Upload>, ProblemHttpResult>> Copy(
        IUploadRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        [FromBody] CopyUploadRequest request,
        CancellationToken token
    )
    {
        var (outcome, upload) = await repo.Copy(Caller(user), id, request.CategoryId, token);

        return upload != null
            ? TypedResults.Created($"/api/v1/uploads/{upload.Id}", upload)
            : RefuseUpload(outcome);
    }

    // as a download, whatever it is: nothing has looked inside it yet, and it must not be shown as a
    // page of this site
    static async Task<Results<PhysicalFileHttpResult, NotFound>> GetOriginal(
        IUploadRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        CancellationToken token
    ) =>
        await repo.GetOriginal(Caller(user), id, token) is { } original
            ? TypedResults.PhysicalFile(original.Path, "application/octet-stream", original.FileName, enableRangeProcessing: true)
            : TypedResults.NotFound();

    static async Task<Results<NoContent, ProblemHttpResult>> Delete(
        IUploadRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        CancellationToken token
    ) =>
        await repo.Delete(Caller(user), id, token)
            ? TypedResults.NoContent()
            : RefuseUpload(AccessOutcome.NotFound);

    static ProblemHttpResult DiskIsFull() =>
        TypedResults.Problem(
            "There is not enough room on the server right now. An admin has to make some.",
            statusCode: StatusCodes.Status507InsufficientStorage);

    // nobody has the empty id, so somebody signed in and not let in yet is refused like a stranger
    static Guid Caller(ClaimsPrincipal user) => user.GetMediaUserId() ?? Guid.Empty;
}
