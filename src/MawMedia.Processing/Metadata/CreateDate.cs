namespace MawMedia.Processing.Metadata;

public static class CreateDate
{
    /*
        the zone a capture time is read in when the file does not say which: where the media is almost always taken.
        a time zone rather than a fixed offset, so a summer date gets daylight time and a winter date standard time.
    */
    public static readonly TimeZoneInfo AssumedTimeZone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    // the instant the media was captured, which is what media are ordered by in a category (media.created).  an
    // instant rather than the device's clock time, so a clock setting changed partway through - daylight saving, or
    // a time zone when travelling - still leaves them in the order they were taken (see ExifInfo.CaptureTime).
    //
    // some files have no (or an invalid, ex: 0000:00:00) create date - screenshots, pngs, images from messaging apps
    // that strip metadata - so fall back to the file's last modified time, which typically still reflects when it was
    // created and keeps the media in a sensible order.
    public static DateTimeOffset Resolve(ExifInfo? exif, FileInfo file, TimeZoneInfo? assumeZone = null) =>
        Resolve(exif, new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero), assumeZone);

    // for a file whose modified time was noted elsewhere, as it does not survive being uploaded
    public static DateTimeOffset Resolve(ExifInfo? exif, DateTimeOffset fileModified, TimeZoneInfo? assumeZone = null) =>
        exif?.CaptureTime?.ToInstant(assumeZone ?? AssumedTimeZone) ?? fileModified;
}
