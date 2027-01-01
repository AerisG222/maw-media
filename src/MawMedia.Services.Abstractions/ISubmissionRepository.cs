using MawMedia.Models;

namespace MawMedia.Services.Abstractions;

// adding photos to a category, and approving what others add: see docs/content-management.md,
// section 4.10
//
// every change is to all of the photos named, or none
public interface ISubmissionRepository
{
    Task<IReadOnlyList<Submission>> GetSubmissions(Guid userId, string baseUrl, CancellationToken token = default);

    // null for a category the caller can neither see nor has anything waiting in
    Task<CategorySubmissions?> GetCategorySubmissions(Guid userId, string baseUrl, Guid categoryId, CancellationToken token = default);
    Task<IReadOnlyList<UnfiledMedia>> GetUnfiledMedia(Guid userId, string baseUrl, CancellationToken token = default);

    // wait has them wait even when the caller could publish them at once
    Task<AccessOutcome> Add(Guid userId, Guid categoryId, Guid[] mediaIds, bool wait, CancellationToken token = default);

    // for whoever added them, or runs the category
    Task<AccessOutcome> Remove(Guid userId, Guid categoryId, Guid[] mediaIds, CancellationToken token = default);

    // from one category to another, for whoever decides about both
    Task<AccessOutcome> Move(Guid userId, Guid categoryId, Guid[] mediaIds, Guid toCategoryId, CancellationToken token = default);

    // groupIds restricts them to some of the groups the category is shared with, or null does not
    Task<AccessOutcome> Approve(Guid userId, Guid categoryId, Guid[] mediaIds, Guid[]? groupIds, CancellationToken token = default);
    Task<AccessOutcome> Decline(Guid userId, Guid categoryId, Guid[] mediaIds, string? reason, CancellationToken token = default);
}
