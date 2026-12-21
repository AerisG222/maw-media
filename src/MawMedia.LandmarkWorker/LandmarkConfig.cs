using MawMedia.Services.Abstractions;

namespace MawMedia.LandmarkWorker;

// the "Landmarks" config section.  the defaults are the production values; see
// docs/landmarks.md, "The worker", for why each is what it is.
//
// there is no switch to turn the worker on, and no poll interval: it is a job
// (MawMedia.Jobs landmarks) run by a systemd timer, and the timer is both -
// see deploy/templates/maw-media-landmarks.timer.j2
public sealed class LandmarkConfig
{
    // the budget for one pass, across both wikimedia hosts.  what is left over is
    // picked up by the next pass, so the backlog drains at a steady rate rather
    // than in a burst
    public int MaxRequestsPerRun { get; set; } = 300;

    public int PerRequestDelayInMillis { get; set; } = 2000;

    // the cell's half diagonal plus the 250m a card shows - see "Cells, not locations"
    public int SearchRadiusInMeters { get; set; } = 320;

    public int RefreshAfterDays { get; set; } = 365;

    // see WikimediaUserAgent - {version} is replaced with the release's version
    public string UserAgent { get; set; } = WikimediaUserAgent.DefaultTemplate;

    // the user agent as sent
    public string BuildUserAgent() => WikimediaUserAgent.Build(UserAgent);

    // an admin - every landmark function refuses anyone else.  falls back to
    // LocationCorrection:UserId when not set
    public Guid UserId { get; set; } = Guid.Empty;
}
