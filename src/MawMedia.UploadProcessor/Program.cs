using MawMedia.UploadProcessor;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// makes thumbnails and the like from what is uploaded.  asks the api for work, wherever it runs, and gives back what
// it made: docs/content-management.md, section 5.2.  it always runs, unlike the jobs (MawMedia.Jobs), or thumbnails
// would wait for a timer.
//
// it opens files from anybody, so it has no database, and nothing of the api's disk.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

builder.Configuration
    .AddEnvironmentVariables("MAW_MEDIA_");

// journald stamps each line itself
builder.Logging
    .AddSimpleConsole(opts => opts.SingleLine = true);

var config = builder.Configuration.GetSection(UploadProcessorConfig.SECTION).Get<UploadProcessorConfig>() ?? new();

if (config.FindMissing().ToList() is { Count: > 0 } missing)
{
    Console.Error.WriteLine($"missing settings: {string.Join(", ", missing.Select(m => $"MAW_MEDIA_{UploadProcessorConfig.SECTION}__{m}"))}");
    return 2;
}

builder.Services
    .AddUploadProcessor(builder.Configuration)
    .AddHostedService<ProcessorService>()
    .Configure<HostOptions>(opts => opts.ShutdownTimeout = ProcessorService.Grace + TimeSpan.FromSeconds(30));

using var host = builder.Build();

await host.RunAsync();

return Environment.ExitCode;
