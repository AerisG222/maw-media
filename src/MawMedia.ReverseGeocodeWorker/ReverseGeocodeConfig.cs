namespace MawMedia.ReverseGeocodeWorker;

// the "ReverseGeocode" config section.  how often it runs is the systemd timer's
// to say - see deploy/templates/maw-media-reverse-geocode.timer.j2
public sealed class ReverseGeocodeConfig
{
    // google's free tier is 10,000 lookups a month.  the job runs once a day, so
    // 300 a run (9,300 in a 31 day month) stays comfortably under it
    public int MaxLookupsPerRun { get; set; } = 300;

    // a secret: from the environment (MAW_MEDIA_ReverseGeocode__GoogleApiKey), never
    // the command line, where every user on the host could read it
    public string GoogleApiKey { get; set; } = "";

    // an admin - get_locations_without_metadata and set_location_metadata refuse
    // anyone else.  falls back to LocationCorrection:UserId when not set
    public Guid UserId { get; set; } = Guid.Empty;
}
