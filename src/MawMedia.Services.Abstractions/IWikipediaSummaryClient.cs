using MawMedia.Models;

namespace MawMedia.Services.Abstractions;

public interface IWikipediaSummaryClient
{
    // null when wikipedia has no such article
    Task<LandmarkSummary?> GetSummary(string title, CancellationToken token = default);
}
