using System.Text.Json;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using MawMedia.Services.Models;
using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.Serialization.SystemTextJson;
using Npgsql;

namespace MawMedia.Services;

public sealed class StatRepository
    : BaseRepository, IStatRepository
{
    // how media.get_admin_summary writes its json.  a key missing from it is an error
    // rather than a zero, which on a page of counts would pass for an answer
    static readonly JsonSerializerOptions _summaryJsonOpts = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    }.ConfigureForNodaTime(DateTimeZoneProviders.Tzdb);

    public StatRepository(
        ILogger<StatRepository> log,
        NpgsqlConnection conn
    ) : base(log, conn)
    {

    }

    public async Task<IEnumerable<YearStat>> GetStats(Guid userId, CancellationToken token = default)
    {
        var stats = await Query<YearStatRecord>(
            "SELECT * FROM media.get_stats(@userId);",
            new
            {
                userId
            },
            token
        );

        return stats
            .GroupBy(s => s.Year)
            .Select(g => new YearStat(
                g.Key,
                g.First().CategoryCount,
                g.Select(x => new MediaTypeStat(
                    x.MediaType,
                    x.MediaCount,
                    x.FileSize,
                    x.Duration
                ))
            ));
    }

    public async Task<AdminSummary?> GetAdminSummary(Guid userId, CancellationToken token = default)
    {
        var json = await ExecuteScalar<string>(
            "SELECT media.get_admin_summary(@userId);",
            new
            {
                userId
            },
            token
        );

        return json == null
            ? null
            : JsonSerializer.Deserialize<AdminSummary>(json, _summaryJsonOpts);
    }

    public async Task<IReadOnlyList<GpsOverrideReview>?> GetGpsOverrideReview(Guid userId, CancellationToken token = default)
    {
        // asked separately, as MediaRepository.GetRestrictedMedia does: no rows is
        // both "not allowed" and "nothing to review"
        if (!await ExecuteScalar<bool>("SELECT media.has_permission(@userId, @permission);", new { userId, permission = Permissions.GpsEdit }, token))
        {
            return null;
        }

        return [.. await Query<GpsOverrideReview>(
            "SELECT * FROM media.get_gps_override_review(@userId);",
            new
            {
                userId
            },
            token
        )];
    }

    public async Task<IEnumerable<CategoryStat>> GetStatsForYear(Guid userId, short year, CancellationToken token = default)
    {
        var stats = await Query<CategoryStatRecord>(
            "SELECT * FROM media.get_stats_for_year(@userId, @year);",
            new
            {
                userId,
                year
            },
            token
        );

        return stats
            .GroupBy(s => s.CategoryId)
            .Select(g => new CategoryStat(
                g.First().CategoryId,
                g.First().CategoryName,
                g.Select(x => new MediaTypeStat(
                    x.MediaType,
                    x.MediaCount,
                    x.FileSize,
                    x.Duration
                ))
            ));
    }
}
