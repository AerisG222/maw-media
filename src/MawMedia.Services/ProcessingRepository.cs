using System.Text.Json;
using System.Text.RegularExpressions;
using MawMedia.Models;
using MawMedia.Processing;
using MawMedia.Processing.Metadata;
using MawMedia.Processing.Scale;
using MawMedia.Processing.Work;
using MawMedia.Services.Abstractions;
using MawMedia.Services.Models;
using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.Serialization.SystemTextJson;
using Npgsql;

namespace MawMedia.Services;

public sealed partial class ProcessingRepository
    : BaseRepository, IProcessingRepository
{
    // whoever has a task renews it well before.  one that is switched off holds it up for this long
    static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);

    const int MAX_ATTEMPTS = 3;

    // how media.get_processing_status writes its json, as strict as StatRepository's for its own
    static readonly JsonSerializerOptions _statusJson = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    }.ConfigureForNodaTime(DateTimeZoneProviders.Tzdb);

    readonly ProcessingStore _store;
    readonly UploadStore _uploads;
    readonly ISearchRefresher _search;

    public ProcessingRepository(
        ILogger<ProcessingRepository> log,
        NpgsqlConnection conn,
        ProcessingStore store,
        UploadStore uploads,
        ISearchRefresher search
    ) : base(log, conn)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(uploads);
        ArgumentNullException.ThrowIfNull(search);

        _store = store;
        _uploads = uploads;
        _search = search;
    }

    public bool HasRoomFor(long bytes) => _store.HasRoomFor(bytes);

    public Task NoteProcessor(ProcessingRequest request, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return Execute(
            "SELECT media.note_processor(@name, @stages, @version);",
            new { name = request.Processor, stages = ToNumbers(request.Stages), version = request.SettingsVersion },
            token);
    }

    public async Task<ProcessingClaim?> Claim(string processor, IReadOnlyList<ProcessingStage> stages, CancellationToken token = default)
    {
        var claimId = Guid.CreateVersion7();

        var claimed = await ExecuteScalarInTransaction<bool>(
            "SELECT media.claim_processing_task(@claimId, @processor, @stages, @lease, @maxAttempts);",
            new { claimId, processor, stages = ToNumbers(stages), lease = Lease, maxAttempts = MAX_ATTEMPTS },
            token);

        // thrown away between the two, if there is no record
        if (!claimed || await GetRecord(claimId, token) is not { } record)
        {
            return null;
        }

        _log.LogInformation("{PROCESSOR} has claim {CLAIM}, for {STAGE} of upload {UPLOAD}", processor, claimId, (ProcessingStage)record.Stage, record.UploadId);

        return new ProcessingClaim(
            claimId,
            (ProcessingStage)record.Stage,
            record.MediaType switch
            {
                "photo" => MediaType.Image,
                "video" => MediaType.Video,
                _ => null
            },
            record.FileSize ?? 0,
            (int)Lease.TotalSeconds);
    }

    public Task<bool> Renew(Guid claimId, CancellationToken token = default) =>
        ExecuteScalarInTransaction<bool>("SELECT media.renew_processing_claim(@claimId, @lease);", new { claimId, lease = Lease }, token);

    public async Task<string?> GetSourcePath(Guid claimId, CancellationToken token = default) =>
        await GetRecord(claimId, token) is { UploadedBy: { } userId, UploadId: { } uploadId }
            ? _uploads.GetOriginalPath(userId, uploadId)
            : null;

    public async Task<(AppendOutcome Outcome, long ReceivedBytes)> Append(Guid claimId, string scale, bool isPoster, long offset, long length, Stream content, CancellationToken token = default) =>
        await GetRecord(claimId, token) == null
            ? (AppendOutcome.NotFound, 0)
            : await _store.Append(claimId, scale, isPoster, offset, length, content, token);

    public async Task<(ProcessingOutcome Outcome, string? Problem)> Complete(Guid claimId, ProcessingResult result, CancellationToken token = default)
    {
        if (await GetRecord(claimId, token) is not { } record)
        {
            _store.Discard(claimId);

            return (ProcessingOutcome.Gone, null);
        }

        if (FindProblem(claimId, record, result) is { } problem)
        {
            _log.LogWarning("Claim {CLAIM} was not done right: {PROBLEM}", claimId, problem);

            return (ProcessingOutcome.Invalid, problem);
        }

        var mediaId = record.MediaId ?? Guid.CreateVersion7();
        var taken = CreateDate.Resolve(
            result.Metadata is { } metadata ? new ExifInfo(metadata) : null,
            record.FileModified?.ToDateTimeOffset() ?? DateTimeOffset.UtcNow);
        var name = GetName(record, taken);
        var done = false;

        try
        {
            // before the database says they are there
            foreach (var file in result.Files)
            {
                _store.Publish(claimId, file.Scale, file.IsPoster, mediaId, GetFileName(name, result.MediaType, file.IsPoster));
            }

            done = await ExecuteScalarInTransaction<bool>(
                "SELECT media.complete_processing_task(@claimId, @mediaId, @mediaType, @taken, @duration, @metadata::JSONB, @files::JSONB, @nextStages);",
                new
                {
                    claimId,
                    mediaId,
                    mediaType = result.MediaType == MediaType.Video ? "video" : "photo",
                    // the database takes them in utc only
                    taken = taken.ToUniversalTime(),
                    duration = result.Duration,
                    metadata = result.Metadata is { } m ? RemoveNulls(m) : null,
                    files = JsonSerializer.Serialize(
                        result.Files.Select(f => new
                        {
                            scale = f.Scale,
                            path = ProcessingStore.BuildPath(mediaId, f.Scale, GetFileName(name, result.MediaType, f.IsPoster)),
                            isPoster = f.IsPoster,
                            width = f.Width,
                            height = f.Height,
                            bytes = f.Bytes
                        })),
                    nextStages = ToNumbers(GetNextStages(result))
                },
                // all of it or none, whatever becomes of whoever asked
                CancellationToken.None);
        }
        finally
        {
            if (!done && record.MediaId == null)
            {
                _store.DeleteMedia(mediaId);
            }
        }

        _store.Discard(claimId);

        if (!done)
        {
            return (ProcessingOutcome.Gone, null);
        }

        if (record.MediaId == null)
        {
            _search.Request();
        }

        _log.LogInformation("Claim {CLAIM} is done, for media {MEDIA}", claimId, mediaId);

        return (ProcessingOutcome.Done, null);
    }

    public async Task<bool> Fail(Guid claimId, ProcessingFailure failure, CancellationToken token = default)
    {
        // before it is no more
        var record = await GetRecord(claimId, token);

        var status = await ExecuteScalarInTransaction<string?>(
            "SELECT media.fail_processing_task(@claimId, @error, @refuse, @maxAttempts);",
            new { claimId, error = failure.Error, refuse = failure.Refuse, maxAttempts = MAX_ATTEMPTS },
            CancellationToken.None);

        _store.Discard(claimId);

        if (status == "refused" && record is { UploadedBy: { } userId, UploadId: { } uploadId })
        {
            _uploads.Delete(userId, uploadId);
        }

        _log.LogWarning("Claim {CLAIM} failed, and is now {STATUS}: {ERROR}", claimId, status ?? "gone", failure.Error);

        return status != null;
    }

    public async Task<ProcessingStatus?> GetStatus(Guid userId, CancellationToken token = default) =>
        await ExecuteScalar<string>(
            "SELECT media.get_processing_status(@userId, @version);",
            new { userId, version = ScalePlan.SETTINGS_VERSION },
            token) is { } json
            ? JsonSerializer.Deserialize<ProcessingStatus>(json, _statusJson)
            : null;

    public async Task<AccessOutcome> Retry(Guid userId, IReadOnlyList<Guid>? taskIds, CancellationToken token = default) =>
        (AccessOutcome)await ExecuteScalarInTransaction<int>(
            "SELECT media.retry_processing_tasks(@userId, @taskIds);",
            new { userId, taskIds = taskIds?.ToArray() },
            token);

    static short[] ToNumbers(IEnumerable<ProcessingStage> stages) => [.. stages.Select(s => (short)s)];

    // it has to be all that the stage is for, and nothing else, as nobody else will make what is missing
    string? FindProblem(Guid claimId, ProcessingClaimRecord record, ProcessingResult result)
    {
        if (result.Width <= 0 || result.Height <= 0)
        {
            return "The source has no size.";
        }

        if (record.MediaType != null && record.MediaType != (result.MediaType == MediaType.Video ? "video" : "photo"))
        {
            return $"This is a {record.MediaType}.";
        }

        var expected = ScalePlan
            .ForStage((ProcessingStage)record.Stage, result.MediaType, result.Width, result.Height)
            .ToDictionary(s => (s.Code, s.IsPoster));

        if (result.Files.Count != expected.Count || !expected.Keys.ToHashSet().SetEquals(result.Files.Select(f => (f.Scale, f.IsPoster))))
        {
            return $"These should be the files: {string.Join(", ", expected.Keys.Select(k => k.IsPoster ? $"{k.Code} (poster)" : k.Code))}.";
        }

        foreach (var file in result.Files)
        {
            var scale = expected[(file.Scale, file.IsPoster)];

            if (file.Width <= 0 || file.Height <= 0 || file.Width > scale.Width || file.Height > scale.Height)
            {
                return $"{file.Scale} can not be {file.Width} x {file.Height}.";
            }

            if (!_store.IsComplete(claimId, file.Scale, file.IsPoster, result.MediaType == MediaType.Video && !file.IsPoster, file.Bytes))
            {
                return $"{file.Scale} is not all here, or not what it should be.";
            }
        }

        return null;
    }

    // those after the first that there is something to make in
    static IEnumerable<ProcessingStage> GetNextStages(ProcessingResult result) =>
        Enum.GetValues<ProcessingStage>()
            .Where(s => s != ProcessingStage.Preview && ScalePlan.ForStage(s, result.MediaType, result.Width, result.Height).Count > 0);

    // what all its files are called.  made from the name it was uploaded with, as the publisher does, and
    // from when it was taken where that leaves nothing, as it does of one in chinese
    static string GetName(ProcessingClaimRecord record, DateTimeOffset taken)
    {
        if (record.MediaPath != null)
        {
            // a slug has no dots
            return Path.GetFileName(record.MediaPath).Split('.')[0];
        }

        var slug = SlugHelper.MakeSafeSlug(Path.GetFileNameWithoutExtension(record.FileName ?? ""));

        // a path may not be longer than this in all.  far more than any camera makes
        return slug.Length > 0
            ? slug[..Math.Min(slug.Length, 100)].Trim('-')
            : taken.ToString("yyyy-MM-dd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
    }

    static string GetFileName(string name, MediaType type, bool isPoster) =>
        (type, isPoster) switch
        {
            (MediaType.Video, true) => $"{name}.poster.avif",
            (MediaType.Video, false) => $"{name}.mp4",
            _ => $"{name}.avif"
        };

    // cameras fill unused fields with them, and postgres has none in text
    internal static string RemoveNulls(JsonElement json) => NullCharacter().Replace(json.GetRawText(), "$1");

    // not where the backslash is itself escaped, and so just a backslash before some letters
    [GeneratedRegex(@"(?<!\\)((?:\\\\)*)\\u0000")]
    private static partial Regex NullCharacter();

    async Task<ProcessingClaimRecord?> GetRecord(Guid claimId, CancellationToken token) =>
        await QuerySingle<ProcessingClaimRecord>("SELECT * FROM media.get_processing_claim(@claimId);", new { claimId }, token);
}
