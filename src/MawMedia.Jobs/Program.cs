using System.Runtime.InteropServices;
using MawMedia.Jobs;
using MawMedia.Jobs.ArchiveUploads;
using MawMedia.Jobs.Landmarks;
using MawMedia.Jobs.LocationCorrection;
using MawMedia.Jobs.ReverseGeocode;
using MawMedia.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// one pass of one of maw-media's background jobs, then exit.  each is run by its
// own systemd timer (deploy/templates/maw-media-*.timer.j2), in its own container
// from the maw-media-jobs image, beside the api rather than inside it: the api
// only serves requests, a deploy or restart of it never cuts a pass short, and
// a job is turned on, off or paused with its timer.
//
//     MawMedia.Jobs archive-uploads        a second copy of what people upload, on aws
//     MawMedia.Jobs landmarks              see docs/landmarks.md
//     MawMedia.Jobs location-correction
//     MawMedia.Jobs reverse-geocode        google's address and points of interest
//
// exits 0 when the pass ran (a pass that stopped early, say on a 429, still ran -
// the next one carries on), 1 when it could not or some of its work failed, 2 for
// a command it does not know
if (args.Length == 0 || !Job.TryGet(args[0], out var job))
{
    Console.Error.WriteLine($"usage: MawMedia.Jobs [{string.Join(" | ", Job.Names)}]");
    return 2;
}

// settings beside the program, wherever it is started from (a dev script, the unit)
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args[1..],
    ContentRootPath = AppContext.BaseDirectory
});

builder.Configuration
    .AddEnvironmentVariables("MAW_MEDIA_");

// journald stamps each line itself
builder.Logging
    .AddSimpleConsole(opts => opts.SingleLine = true);

builder.Services
    .AddNpgsql(builder.Configuration)
    // MediaRepository asks for one.  nothing the jobs call reads through it
    .AddHybridCache()
        .Services
    .AddJobRepositories()
    .AddLandmarkUpdater(builder.Configuration)
    .AddLocationFixer(builder.Configuration)
    .AddReverseGeocodeUpdater(builder.Configuration)
    .AddUploadArchiver(builder.Configuration);

// built but never started: a job is one pass, run below, not a hosted service
using var host = builder.Build();

var log = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("MawMedia.Jobs");

// podman stop, or systemd stopping the unit, sends SIGTERM: end the pass where
// it is.  each job leaves what it was part way through to the next pass
using var stopping = new CancellationTokenSource();

void Stop(PosixSignalContext context)
{
    context.Cancel = true;
    stopping.Cancel();
}

using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
using var sigint = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);

await using var scope = host.Services.CreateAsyncScope();

try
{
    return await job.Run(scope.ServiceProvider, log, stopping.Token);
}
catch (OperationCanceledException) when (stopping.IsCancellationRequested)
{
    log.LogWarning("{Job} stopped before it finished.", job.Name);
    return 1;
}
catch (Exception ex)
{
    log.LogError(ex, "{Job} failed.", job.Name);
    return 1;
}
