using System.Text.Json;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Logging;
using NodaTime.Text;
using Npgsql;

namespace MawMedia.Services;

public sealed class LandmarkRepository
    : BaseRepository, ILandmarkRepository
{
    // the json shapes media.set_landmark_cell_result and media.set_landmark_classes
    // read - snake case, dates as iso strings
    static readonly JsonSerializerOptions _jsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public LandmarkRepository(
        ILogger<LandmarkRepository> log,
        NpgsqlConnection conn
    ) : base(log, conn)
    {

    }

    public async Task<IReadOnlyList<LandmarkCell>> GetCellsToLookup(
        Guid userId,
        int limit,
        int refreshAfterDays,
        CancellationToken token = default
    ) =>
        (await Query<LandmarkCell>(
            """
            SELECT
                cell_latitude AS latitude,
                cell_longitude AS longitude
            FROM media.get_landmark_cells_to_lookup(@userId, @limit, MAKE_INTERVAL(days => @refreshAfterDays));
            """,
            new
            {
                userId,
                limit,
                refreshAfterDays
            },
            token
        )).ToList();

    public async Task<int> SetCellResult(
        Guid userId,
        LandmarkCell cell,
        IReadOnlyList<LandmarkFound> landmarks,
        CancellationToken token = default
    )
    {
        ArgumentNullException.ThrowIfNull(cell);
        ArgumentNullException.ThrowIfNull(landmarks);

        var payload = JsonSerializer.Serialize(
            landmarks.Select(l => new
            {
                Id = l.WikidataId,
                l.Title,
                l.Latitude,
                l.Longitude,
                Began = FormatDate(l.Began),
                BeganPrecision = l.Began?.Precision,
                Ended = FormatDate(l.Ended),
                EndedPrecision = l.Ended?.Precision,
                l.Classes
            }),
            _jsonOpts
        );

        return await ExecuteScalarInTransaction<int>(
            "SELECT media.set_landmark_cell_result(@userId, @latitude, @longitude, @payload::JSONB);",
            new
            {
                userId,
                latitude = cell.Latitude,
                longitude = cell.Longitude,
                payload
            },
            token
        );
    }

    public async Task<int> SetCellFailure(
        Guid userId,
        LandmarkCell cell,
        string error,
        CancellationToken token = default
    )
    {
        ArgumentNullException.ThrowIfNull(cell);

        return await ExecuteScalarInTransaction<int>(
            "SELECT media.set_landmark_cell_failure(@userId, @latitude, @longitude, @error);",
            new
            {
                userId,
                latitude = cell.Latitude,
                longitude = cell.Longitude,
                error
            },
            token
        );
    }

    public async Task<IReadOnlyList<string>> GetClassesToFetch(
        Guid userId,
        int limit,
        CancellationToken token = default
    ) =>
        (await Query<string>(
            "SELECT wikidata_id FROM media.get_landmark_classes_to_fetch(@userId, @limit);",
            new
            {
                userId,
                limit
            },
            token
        )).ToList();

    public async Task<int> SetClasses(
        Guid userId,
        IReadOnlyList<LandmarkClassFound> classes,
        CancellationToken token = default
    )
    {
        ArgumentNullException.ThrowIfNull(classes);

        var payload = JsonSerializer.Serialize(
            classes.Select(c => new
            {
                Id = c.WikidataId,
                c.Label,
                c.Parents
            }),
            _jsonOpts
        );

        return await ExecuteScalarInTransaction<int>(
            "SELECT media.set_landmark_classes(@userId, @payload::JSONB);",
            new
            {
                userId,
                payload
            },
            token
        );
    }

    public async Task<IReadOnlyList<MediaLandmark>> GetMediaLandmarks(
        Guid userId,
        Guid mediaId,
        CancellationToken token = default
    ) =>
        (await Query<MediaLandmark>(
            """
            SELECT
                landmark_id AS id,
                title,
                distance_meters,
                bearing_degrees
            FROM media.get_media_landmarks(@userId, @mediaId);
            """,
            new
            {
                userId,
                mediaId
            },
            token
        )).ToList();

    public Task<string?> GetLandmarkTitle(
        Guid userId,
        string landmarkId,
        CancellationToken token = default
    ) =>
        ExecuteScalar<string>(
            "SELECT media.get_landmark_title(@userId, @landmarkId);",
            new
            {
                userId,
                landmarkId
            },
            token
        );

    public async Task<IReadOnlyList<LandmarkType>> GetLandmarkTypes(
        Guid userId,
        CancellationToken token = default
    ) =>
        (await Query<LandmarkType>(
            """
            SELECT
                wikidata_id AS id,
                label,
                landmark_count,
                hidden,
                hidden_by_rule,
                hidden_override,
                gone
            FROM media.get_landmark_classes(@userId);
            """,
            new
            {
                userId
            },
            token
        )).ToList();

    public async Task<int> SetLandmarkTypeHidden(
        Guid userId,
        string typeId,
        bool? hidden,
        CancellationToken token = default
    ) =>
        await ExecuteScalarInTransaction<int>(
            "SELECT media.set_landmark_class_hidden(@userId, @typeId, @hidden);",
            new
            {
                userId,
                typeId,
                hidden
            },
            token
        );

    static string? FormatDate(LandmarkDate? date) =>
        date == null ? null : LocalDatePattern.Iso.Format(date.Date);
}
