using System.Threading.Channels;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MawMedia.Services;

// rebuilds the copy search works from, soon after something it covers has changed.
//
// here rather than in the request that made the change, as it takes seconds over the whole
// library and nothing the caller is waiting for depends on it.  one still pending when the api
// stops is not kept: the nightly maintenance rebuilds it anyway (pg-maintenance.service.j2).
public sealed class SearchRefresher
    : BackgroundService, ISearchRefresher
{
    const int TIMEOUT_IN_SECONDS = 300;

    static readonly TimeSpan DefaultDelay = TimeSpan.FromSeconds(5);

    // holds one: a request made while another waits asks for the same thing
    readonly Channel<bool> _requests = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite
    });

    readonly ILogger _log;
    readonly NpgsqlDataSource _dataSource;
    readonly TimeSpan _delay;

    public SearchRefresher(ILogger<SearchRefresher> log, NpgsqlDataSource dataSource)
        : this(log, dataSource, DefaultDelay)
    {

    }

    internal SearchRefresher(ILogger<SearchRefresher> log, NpgsqlDataSource dataSource, TimeSpan delay)
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(dataSource);

        _log = log;
        _dataSource = dataSource;
        _delay = delay;
    }

    public void Request() => _requests.Writer.TryWrite(true);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (await _requests.Reader.WaitToReadAsync(stoppingToken))
        {
            // somebody naming one category is often about to change another
            await Task.Delay(_delay, stoppingToken);

            // taken before the rebuild, so that a change made during it asks for another
            _requests.Reader.TryRead(out _);

            try
            {
                await using var command = _dataSource.CreateCommand("SELECT media.refresh_category_search();");

                command.CommandTimeout = TIMEOUT_IN_SECONDS;

                await command.ExecuteNonQueryAsync(stoppingToken);

                _log.LogInformation("Search is up to date");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // not tried again until the next change, or tonight: it is only out of date
                _log.LogError(ex, "Unable to bring search up to date: {ERROR}", ex.Message);
            }
        }
    }
}
