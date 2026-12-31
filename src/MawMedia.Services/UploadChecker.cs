using System.Threading.Channels;
using Dapper;
using MawMedia.Services.Abstractions;
using MawMedia.Services.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace MawMedia.Services;

// hashes files that have arrived, which decides whether each is kept: see funcs/media.finish_upload.sql.
// also throws away what was never finished, by whoever uploads or by whoever processes.
//
// not in the request that brought the last of a file, as 20 GB take minutes, which is longer than the
// gateway waits.  what is to be done is read from the database, so nothing is lost when the api stops.
public sealed class UploadChecker
    : BackgroundService, IUploadChecker
{
    static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    // holds one, for the reason SearchRefresher gives
    readonly Channel<bool> _requests = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite
    });

    readonly ILogger _log;
    readonly NpgsqlDataSource _dataSource;
    readonly UploadStore _store;
    readonly ProcessingStore _processing;
    readonly TimeSpan _abandonedAfter;

    public UploadChecker(
        ILogger<UploadChecker> log,
        NpgsqlDataSource dataSource,
        UploadStore store,
        ProcessingStore processing,
        IOptions<UploadConfig> config
    )
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(processing);
        ArgumentNullException.ThrowIfNull(config);

        _log = log;
        _dataSource = dataSource;
        _store = store;
        _processing = processing;
        _abandonedAfter = TimeSpan.FromDays(config.Value.AbandonedAfterDays);
    }

    public void Request() => _requests.Writer.TryWrite(true);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (true)
        {
            try
            {
                await CheckAll(stoppingToken);
                await RemoveAbandoned(stoppingToken);
                await RemoveAbandonedResults(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogError(ex, "Unable to look after uploads: {ERROR}", ex.Message);
            }

            // when something arrives, and every so often for what is abandoned or could not be read
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);

            wait.CancelAfter(Interval);

            try
            {
                await _requests.Reader.ReadAsync(wait.Token);
            }
            catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
            {

            }
        }
    }

    internal async Task CheckAll(CancellationToken token)
    {
        // each once: one that can not be read is tried again the next time
        var tried = new HashSet<Guid>();

        // asked again after each, so that a small one that has just arrived goes before large ones
        while (await GetNext(tried, token) is { } upload)
        {
            tried.Add(upload.Id);

            try
            {
                await Check(upload, token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogError(ex, "Unable to check upload {UPLOAD}: {ERROR}", upload.Id, ex.Message);
            }
        }
    }

    internal async Task RemoveAbandoned(CancellationToken token)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(token);

        var removed = await conn.QueryAsync<UploadFileRecord>(new CommandDefinition(
            "SELECT * FROM media.delete_abandoned_uploads(@before);",
            new { before = DateTime.UtcNow - _abandonedAfter },
            cancellationToken: token));

        foreach (var upload in removed)
        {
            _store.Delete(upload.UserId, upload.Id);

            _log.LogInformation("Removed upload {UPLOAD}, which was never finished", upload.Id);
        }
    }

    // what was sent for a task that somebody else has now, or nobody
    internal async Task RemoveAbandonedResults(CancellationToken token)
    {
        // in this order.  whatever is there has its claim in the database by then, so that one made
        // meanwhile is not taken for an old one
        var there = _processing.GetClaims();

        if (there.Count == 0)
        {
            return;
        }

        await using var conn = await _dataSource.OpenConnectionAsync(token);

        var open = await conn.QueryAsync<Guid>(new CommandDefinition(
            "SELECT * FROM media.get_open_processing_claims();",
            cancellationToken: token));

        foreach (var claim in there.Except(open))
        {
            _processing.Discard(claim);
        }
    }

    async Task<UploadFileRecord?> GetNext(HashSet<Guid> tried, CancellationToken token)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(token);

        return (await conn.QueryAsync<UploadFileRecord>(new CommandDefinition(
            "SELECT * FROM media.get_unchecked_uploads();",
            cancellationToken: token))).FirstOrDefault(u => !tried.Contains(u.Id));
    }

    async Task Check(UploadFileRecord upload, CancellationToken token)
    {
        var sha256 = await _store.Finish(upload.UserId, upload.Id, upload.FileSize, token);

        // not held open while hashing
        await using var conn = await _dataSource.OpenConnectionAsync(token);

        var status = await conn.ExecuteScalarAsync<string?>(new CommandDefinition(
            "SELECT media.finish_upload(@id, @sha256);",
            new { id = upload.Id, sha256 },
            cancellationToken: token));

        if (status != UploadStatus.Received)
        {
            _store.Delete(upload.UserId, upload.Id);
        }

        _log.LogInformation("Checked upload {UPLOAD}: {STATUS}", upload.Id, status ?? "gone");
    }
}
