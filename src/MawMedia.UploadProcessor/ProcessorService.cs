using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MawMedia.UploadProcessor;

// asks for a task, does it, and asks for the next.  one at a time
sealed class ProcessorService(ProcessingClient client, TaskRunner runner, IOptions<UploadProcessorConfig> config, IHostApplicationLifetime lifetime, ILogger<ProcessorService> log)
    : BackgroundService
{
    // how long what is under way may still take once this is told to stop: enough for a photo, and most of what is
    // sent.  the host waits longer (Program.cs), and what stops the container longer still
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(45);

    static readonly TimeSpan _longestPause = TimeSpan.FromMinutes(5);

    readonly TimeSpan _poll = TimeSpan.FromSeconds(config.Value.PollSeconds);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Tools.Check(stoppingToken);
            runner.CleanScratch();
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            // rather than have every file fail
            log.LogCritical(ex, "This can not process anything here");
            Environment.ExitCode = 1;
            lifetime.StopApplication();

            return;
        }

        log.LogInformation("{NAME} takes {STAGES} from {API}", config.Value.Name, string.Join(", ", config.Value.GetStages()), config.Value.ApiUrl);

        using var work = new CancellationTokenSource();
        using var _ = stoppingToken.Register(() => work.CancelAfter(Grace));

        // in a row.  each makes it wait longer, as what is wrong may not be the files: with a full disk, say, it
        // would otherwise soon have used up the attempts of everything there is
        var failures = 0;

        while (!stoppingToken.IsCancellationRequested)
        {
            var pause = TimeSpan.Zero;

            try
            {
                if (await client.Claim(stoppingToken) is not { } claim)
                {
                    failures = 0;
                    pause = _poll;
                }
                else if (await runner.Run(claim, work.Token))
                {
                    failures = 0;
                }
                else
                {
                    pause = GetPause(++failures);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (SettingsVersionException ex)
            {
                log.LogError("This has to be updated: {ERROR}", ex.Message);
                pause = _longestPause;
            }
            catch (Exception ex)
            {
                pause = GetPause(++failures);
                log.LogWarning("Could not ask for work, and will again in {PAUSE}: {ERROR}", pause, ex.Message);
            }

            try
            {
                await Task.Delay(pause, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    internal static TimeSpan GetPause(int failures) =>
        TimeSpan.FromSeconds(Math.Min(5 * Math.Pow(2, failures - 1), _longestPause.TotalSeconds));
}
