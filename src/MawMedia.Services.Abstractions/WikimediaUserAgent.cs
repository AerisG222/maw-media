namespace MawMedia.Services.Abstractions;

// how maw-media names itself to wikimedia - the landmark job's lookups and the
// api's summaries alike.  wikimedia's user agent policy asks for a way to reach
// the operator, and gives clients that do not identify themselves the lowest
// limits.  here because both the api and MawMedia.LandmarkWorker reference this
// project, and the api no longer references the worker
public static class WikimediaUserAgent
{
    public const string DefaultTemplate = "maw-media/{version} (+https://github.com/AerisG222/maw-media)";

    // {version} is replaced with the release's version - every project is built
    // together, so this assembly's is the release's
    public static string Build(string? template) =>
        (string.IsNullOrWhiteSpace(template) ? DefaultTemplate : template).Replace(
            "{version}",
            typeof(WikimediaUserAgent).Assembly.GetName().Version?.ToString(3) ?? "0.0.0",
            StringComparison.Ordinal
        );
}
