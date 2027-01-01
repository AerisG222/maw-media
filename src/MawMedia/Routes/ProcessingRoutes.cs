using System.Security.Claims;
using MawMedia.Authorization.Claims;
using MawMedia.Models;
using MawMedia.Processing.Scale;
using MawMedia.Processing.Work;
using MawMedia.Services;
using MawMedia.Services.Abstractions;
using MawMedia.ViewModels;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using static MawMedia.Routes.AccessAnswers;

namespace MawMedia.Routes;

// for programs that make thumbnails and the like from uploaded files, wherever they run: see
// docs/content-management.md, section 5.2.
//
// claim a task, fetch the source, send each file made in chunks, and say it is done.  the scope is all
// they have: they are nobody the database knows, and can reach only the file of a task they hold.
//
// 410 for everything about a claim that is over, whatever ended it.  there is nothing left to do then
//
// how it is all going, and trying again what was given up on, are for admins
public static class ProcessingRoutes
{
    const int MAX_NAME_LENGTH = 100;

    // what exiftool says about a file, which is a few hundred kilobytes at most
    const int MAX_RESULT_BYTES = 16 * 1024 * 1024;

    public static RouteGroupBuilder MapProcessingRoutes(this RouteGroupBuilder group)
    {
        group
            .MapGet("/", GetStatus)
            .WithName("get-processing-status")
            .WithSummary("How Processing Is Going")
            .WithDescription("What is waiting at each stage, when each processor last asked for work, and what failed. Admin only.")
            .RequireAuthorization(AuthorizationPolicies.StatsReader);

        group
            .MapPost("/retry", Retry)
            .WithName("retry-processing-tasks")
            .WithSummary("Try Again")
            .WithDescription("Puts failed tasks back in the list of work: those given, or all without any. Admin only.")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapPost("/claims", Claim)
            .WithName("claim-processing-task")
            .WithSummary("Ask for Work")
            .WithDescription("Hands out the next task of these stages, or nothing when there is none")
            .RequireAuthorization(AuthorizationPolicies.MediaProcessor);

        group
            .MapGet("/claims/{id:guid}/source", GetSource)
            .WithName("get-processing-source")
            .WithSummary("The File to Process")
            .WithDescription("The original of the task, in parts if asked for")
            .RequireAuthorization(AuthorizationPolicies.MediaProcessor);

        group
            .MapPut("/claims/{id:guid}/files/{scale}", Append)
            .WithName("append-processed-file")
            .WithSummary("Send a Chunk")
            .WithDescription("Adds the body to one of the files made, at the offset where it ends. Offset 0 starts it over")
            .Accepts<byte[]>("application/octet-stream")
            .WithMetadata(new RequestSizeLimitAttribute(UploadRepository.CHUNK_BYTES))
            .RequireAuthorization(AuthorizationPolicies.MediaProcessor);

        group
            .MapPost("/claims/{id:guid}/renew", Renew)
            .WithName("renew-processing-claim")
            .WithSummary("Keep a Task")
            .WithDescription("To be called well before the lease runs out, for as long as the work takes")
            .RequireAuthorization(AuthorizationPolicies.MediaProcessor);

        group
            .MapPost("/claims/{id:guid}/complete", Complete)
            .WithName("complete-processing-task")
            .WithSummary("A Task Is Done")
            .WithDescription("Once every file of it has been sent. After the first stage the photo or video is in its category")
            .WithMetadata(new RequestSizeLimitAttribute(MAX_RESULT_BYTES))
            .RequireAuthorization(AuthorizationPolicies.MediaProcessor);

        group
            .MapPost("/claims/{id:guid}/fail", Fail)
            .WithName("fail-processing-task")
            .WithSummary("A Task Did Not Work")
            .WithDescription("It is tried again later, a few times. With refuse, the file is nothing that can be shown, and is deleted")
            .RequireAuthorization(AuthorizationPolicies.MediaProcessor);

        return group;
    }

    static async Task<Results<Ok<ProcessingStatus>, ForbidHttpResult>> GetStatus(
        IProcessingRepository repo,
        ClaimsPrincipal user,
        CancellationToken token
    ) =>
        // the function decides who is an admin; null is its refusal
        user.GetMediaUserId() is { } userId && await repo.GetStatus(userId, token) is { } status
            ? TypedResults.Ok(status)
            : TypedResults.Forbid();

    static async Task<Results<NoContent, ForbidHttpResult>> Retry(
        IProcessingRepository repo,
        ClaimsPrincipal user,
        [FromBody] RetryProcessingRequest request,
        CancellationToken token
    ) =>
        user.GetMediaUserId() is { } userId && await repo.Retry(userId, request.TaskIds, token) == AccessOutcome.Applied
            ? TypedResults.NoContent()
            : TypedResults.Forbid();

    static async Task<Results<Ok<ProcessingClaim>, NoContent, ProblemHttpResult>> Claim(
        IProcessingRepository repo,
        [FromBody] ProcessingRequest request,
        CancellationToken token
    )
    {
        if (string.IsNullOrWhiteSpace(request.Processor) || request.Processor.Length > MAX_NAME_LENGTH)
        {
            return Invalid($"A processor needs a name of at most {MAX_NAME_LENGTH} characters.");
        }

        if (request.Stages is not { Count: > 0 } stages || !stages.All(Enum.IsDefined))
        {
            return Invalid("Say which stages to hand out.");
        }

        await repo.NoteProcessor(request, token);

        if (request.SettingsVersion != ScalePlan.SETTINGS_VERSION)
        {
            return TypedResults.Problem(
                $"This processor makes files by version {request.SettingsVersion} of the settings, and this site is at {ScalePlan.SETTINGS_VERSION}.",
                statusCode: StatusCodes.Status409Conflict);
        }

        return await repo.Claim(request.Processor, stages, token) is { } claim
            ? TypedResults.Ok(claim)
            : TypedResults.NoContent();
    }

    static async Task<Results<PhysicalFileHttpResult, ProblemHttpResult>> GetSource(
        IProcessingRepository repo,
        [FromRoute] Guid id,
        CancellationToken token
    ) =>
        await repo.GetSourcePath(id, token) is { } path
            ? TypedResults.PhysicalFile(path, "application/octet-stream", enableRangeProcessing: true)
            : Gone();

    static async Task<Results<Ok<ProcessedFileProgress>, Conflict<ProcessedFileProgress>, ProblemHttpResult>> Append(
        IProcessingRepository repo,
        HttpRequest request,
        [FromRoute] Guid id,
        [FromRoute] string scale,
        [FromQuery] long offset,
        CancellationToken token,
        [FromQuery] bool poster = false
    )
    {
        if (!ProcessingStore.IsScale(scale))
        {
            return Invalid("There is no such size.");
        }

        if (request.ContentLength is not { } length)
        {
            return TypedResults.Problem("The length of the chunk has to be given.", statusCode: StatusCodes.Status411LengthRequired);
        }

        // as for uploads
        if (length > UploadRepository.CHUNK_BYTES)
        {
            return TypedResults.Problem(
                $"A chunk may be at most {UploadRepository.CHUNK_BYTES} bytes.",
                statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        if (!repo.HasRoomFor(length))
        {
            return TypedResults.Problem("There is not enough room on the server right now.", statusCode: StatusCodes.Status507InsufficientStorage);
        }

        var (outcome, received) = await repo.Append(id, scale, poster, offset, length, request.Body, token);

        return outcome switch
        {
            AppendOutcome.Added => TypedResults.Ok(new ProcessedFileProgress(received)),
            // nothing of it is here yet, so it has to begin at 0
            AppendOutcome.OutOfPlace => TypedResults.Conflict(new ProcessedFileProgress(received)),
            AppendOutcome.TooMuch => Invalid("This is larger than any file may be."),
            _ => Gone()
        };
    }

    static async Task<Results<NoContent, ProblemHttpResult>> Renew(
        IProcessingRepository repo,
        [FromRoute] Guid id,
        CancellationToken token
    ) =>
        await repo.Renew(id, token) ? TypedResults.NoContent() : Gone();

    static async Task<Results<NoContent, ProblemHttpResult>> Complete(
        IProcessingRepository repo,
        [FromRoute] Guid id,
        [FromBody] ProcessingResult result,
        CancellationToken token
    )
    {
        if (result.Files == null || result.Files.Any(f => f?.Scale == null) || !Enum.IsDefined(result.MediaType))
        {
            return Invalid("Say what it is, and which files were made.");
        }

        var (outcome, problem) = await repo.Complete(id, result, token);

        return outcome switch
        {
            ProcessingOutcome.Done => TypedResults.NoContent(),
            ProcessingOutcome.Invalid => Invalid(problem!),
            _ => Gone()
        };
    }

    static async Task<Results<NoContent, ProblemHttpResult>> Fail(
        IProcessingRepository repo,
        [FromRoute] Guid id,
        [FromBody] ProcessingFailure failure,
        CancellationToken token
    ) =>
        await repo.Fail(id, failure with { Error = string.IsNullOrWhiteSpace(failure.Error) ? "no reason given" : failure.Error.Replace("\0", "", StringComparison.Ordinal) }, token)
            ? TypedResults.NoContent()
            : Gone();

    static ProblemHttpResult Gone() =>
        TypedResults.Problem("This task is no longer yours.", statusCode: StatusCodes.Status410Gone);
}
