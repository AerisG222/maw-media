using MawMedia.Processing;
using MawMedia.Processing.Scale;
using MawMedia.Processing.Work;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MawMedia.UploadProcessor;

// one task, from fetching the source to saying what became of it
sealed class TaskRunner(ProcessingClient client, SourceInspector inspector, IOptions<UploadProcessorConfig> config, ILogger<TaskRunner> log)
{
    readonly string _scratch = config.Value.ScratchDirectory;
    readonly MediaScaler _scaler = new();

    // what one that was switched off left there.  only what is named like a claim, or by magick, in case it is pointed at the wrong place
    public void CleanScratch()
    {
        var scratch = Directory.CreateDirectory(_scratch);

        foreach (var dir in scratch.EnumerateDirectories().Where(d => Guid.TryParseExact(d.Name, "D", out _)))
        {
            dir.Delete(recursive: true);
        }

        // what did not fit in its memory (MAGICK_TEMPORARY_PATH in the container)
        foreach (var file in scratch.EnumerateFiles("magick-*"))
        {
            file.Delete();
        }
    }

    // false when it did not work, for reasons that may well not be the file's
    public async Task<bool> Run(ProcessingClaim claim, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(claim);

        // fetching a large file and sending what is made of it count as well
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(GetLimit(claim.Stage));

        using var over = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
        var renewing = KeepClaim(claim, over);

        var dir = new DirectoryInfo(Path.Combine(_scratch, claim.Id.ToString()));
        ProcessingFailure failure;

        try
        {
            dir.Create();

            await Process(claim, dir, over.Token);

            return true;
        }
        catch (ClaimOverException)
        {
            log.LogWarning("Claim {CLAIM} is over, and what was made of it is not wanted", claim.Id);

            return true;
        }
        catch (UnusableFileException ex)
        {
            // only the first stage can refuse one.  after that something else is wrong
            failure = new ProcessingFailure(ex.Message, Refuse: claim.Stage == ProcessingStage.Preview);
        }
        catch (OperationCanceledException) when (over.IsCancellationRequested && !limit.IsCancellationRequested)
        {
            log.LogWarning("Claim {CLAIM} went to somebody else", claim.Id);

            return true;
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested)
        {
            failure = new ProcessingFailure(token.IsCancellationRequested ? "the processor was stopped" : $"not done within {GetLimit(claim.Stage)}");
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Claim {CLAIM} did not work", claim.Id);

            failure = new ProcessingFailure(ex.Message);
        }
        finally
        {
            await over.CancelAsync();
            await renewing;

            if (dir.Exists)
            {
                dir.Delete(recursive: true);
            }
        }

        await Report(claim, failure);

        return failure.Refuse;
    }

    async Task Process(ProcessingClaim claim, DirectoryInfo dir, CancellationToken token)
    {
        var start = TimeProvider.System.GetTimestamp();
        var file = new FileInfo(Path.Combine(dir.FullName, "source"));

        await client.Download(claim, file, token);

        var (source, metadata) = await inspector.Inspect(file, token);
        var scaled = await _scaler.Scale(claim.Stage, source, dir.CreateSubdirectory("made"), token);

        foreach (var made in scaled)
        {
            await client.Send(claim, made, token);
        }

        await client.Complete(
            claim,
            new ProcessingResult(
                source.Type,
                source.Width,
                source.Height,
                source.Duration,
                claim.Stage == ProcessingStage.Preview ? metadata : null,
                [.. scaled.Select(s => new ProcessedFile(s.Scale.Code, s.Scale.IsPoster, s.Width, s.Height, s.Bytes))]),
            token);

        log.LogInformation(
            "Claim {CLAIM} is done: {STAGE} of a {WIDTH} x {HEIGHT} {TYPE}, {FILES} files in {SECONDS:0.0} s",
            claim.Id, claim.Stage, source.Width, source.Height, source.Type == MediaType.Video ? "video" : "photo", scaled.Count, TimeProvider.System.GetElapsedTime(start).TotalSeconds);
    }

    // well before it runs out, for as long as the work takes.  ends the work when the claim is over
    async Task KeepClaim(ProcessingClaim claim, CancellationTokenSource over)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(1, claim.LeaseSeconds / 4)));

            while (await timer.WaitForNextTickAsync(over.Token))
            {
                try
                {
                    if (!await client.Renew(claim, over.Token))
                    {
                        await over.CancelAsync();
                    }
                }
                catch (Exception ex) when (!over.IsCancellationRequested)
                {
                    // there is time for a few more
                    log.LogWarning("Claim {CLAIM} was not renewed: {ERROR}", claim.Id, ex.Message);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // the work is done
        }
    }

    // also when this is being stopped, so that the next one need not wait for the claim to run out
    async Task Report(ProcessingClaim claim, ProcessingFailure failure)
    {
        log.LogWarning("Claim {CLAIM} failed, {STAGE}: {ERROR}", claim.Id, claim.Stage, failure.Error);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        try
        {
            await client.Fail(claim, failure, timeout.Token);
        }
        catch (Exception ex)
        {
            // it runs out by itself
            log.LogWarning("Claim {CLAIM} could not be given back: {ERROR}", claim.Id, ex.Message);
        }
    }

    // so that a file made to keep a decoder busy does not do so for ever.  generous, as a lot can be large
    static TimeSpan GetLimit(ProcessingStage stage) => stage switch
    {
        ProcessingStage.Preview or ProcessingStage.View => TimeSpan.FromMinutes(30),
        ProcessingStage.Play => TimeSpan.FromHours(12),
        _ => TimeSpan.FromHours(48)
    };
}
