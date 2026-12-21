namespace MawMedia.LocationCorrectionWorker;

// the "LocationCorrection" config section.  how often it runs is the systemd
// timer's to say - see deploy/templates/maw-media-location-correction.timer.j2
public sealed class LocationCorrectionConfig
{
    public required int PerItemDelayInMillis { get; set; } = 10;
    public required Guid UserId { get; set; } = Guid.Empty;
}
