namespace MawMedia.LandmarkWorker;

// the "Landmarks" config section.  the defaults are the production values; see
// docs/landmarks.md, "The worker", for why each is what it is
public sealed class LandmarkConfig
{
    // off unless turned on, so a deploy never starts calling wikimedia by itself
    public bool Enabled { get; set; }

    public int PollIntervalInMinutes { get; set; } = 60;

    // the budget for one pass, across both wikimedia hosts.  what is left over is
    // picked up by the next pass, so the backlog drains at a steady rate rather
    // than in a burst
    public int MaxRequestsPerRun { get; set; } = 300;

    public int PerRequestDelayInMillis { get; set; } = 2000;

    // the cell's half diagonal plus the 250m a card shows - see "Cells, not locations"
    public int SearchRadiusInMeters { get; set; } = 320;

    public int RefreshAfterDays { get; set; } = 365;

    // wikimedia's user agent policy asks for a way to reach the operator, and
    // gives clients that do not identify themselves the lowest limits.
    // {version} is replaced with this assembly's version
    public string UserAgent { get; set; } = "maw-media/{version} (+https://github.com/AerisG222/maw-media)";

    // the user agent as sent - by the worker, and by the api when it fetches a
    // landmark's summary
    public string BuildUserAgent() =>
        UserAgent.Replace(
            "{version}",
            typeof(LandmarkConfig).Assembly.GetName().Version?.ToString(3) ?? "0.0.0",
            StringComparison.Ordinal
        );

    // an admin - every landmark function refuses anyone else.  falls back to
    // LocationCorrection:UserId when not set
    public Guid UserId { get; set; } = Guid.Empty;
}
