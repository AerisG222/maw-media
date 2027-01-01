using MawMedia.Models;
using MawMedia.Processing.Work;

namespace MawMedia.Services.Abstractions;

// work on uploaded files, for programs that ask for it: see docs/content-management.md, section 5.2.
//
// a claim is what one of them has on a task.  everything here but Claim answers with null or Gone once
// that is over: the task is done, given to somebody else, or what it was for was thrown away
public interface IProcessingRepository
{
    // whether there is room on the disk for that much more
    bool HasRoomFor(long bytes);

    // that it asked, which admins see.  also of one that is to be given nothing
    Task NoteProcessor(ProcessingRequest request, CancellationToken token = default);

    // null when there is nothing for it to do
    Task<ProcessingClaim?> Claim(string processor, IReadOnlyList<ProcessingStage> stages, CancellationToken token = default);

    Task<bool> Renew(Guid claimId, CancellationToken token = default);

    // where the file to process is
    Task<string?> GetSourcePath(Guid claimId, CancellationToken token = default);

    // adds what comes next to one of the files made.  offset 0 starts it over
    Task<(AppendOutcome Outcome, long ReceivedBytes)> Append(Guid claimId, string scale, bool isPoster, long offset, long length, Stream content, CancellationToken token = default);

    // Problem says what is wrong with what was sent, which can be put right and tried again
    Task<(ProcessingOutcome Outcome, string? Problem)> Complete(Guid claimId, ProcessingResult result, CancellationToken token = default);

    Task<bool> Fail(Guid claimId, ProcessingFailure failure, CancellationToken token = default);

    // null for anybody but an admin
    Task<ProcessingStatus?> GetStatus(Guid userId, CancellationToken token = default);

    // what was given up on.  all of it without ids
    Task<AccessOutcome> Retry(Guid userId, IReadOnlyList<Guid>? taskIds, CancellationToken token = default);
}

public enum ProcessingOutcome
{
    Done,
    Gone,
    Invalid
}
