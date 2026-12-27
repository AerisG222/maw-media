using MawMedia.Models;

namespace MawMedia.Services.Abstractions;

public interface IStatRepository
{
    Task<IEnumerable<YearStat>> GetStats(Guid userId, CancellationToken token = default);
    Task<IEnumerable<CategoryStat>> GetStatsForYear(Guid userId, short year, CancellationToken token = default);

    // null when the user is not an admin
    Task<AdminSummary?> GetAdminSummary(Guid userId, CancellationToken token = default);

    // null when the user does not have gps:edit
    Task<IReadOnlyList<GpsOverrideReview>?> GetGpsOverrideReview(Guid userId, CancellationToken token = default);
}
