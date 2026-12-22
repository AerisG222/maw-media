-- the one definition of "this media's mapped location is not what its gps says",
-- read by both media.get_inaccurate_locations (the location-correction job's
-- batch) and media.get_admin_summary (how many are left) so the backlog shown is
-- the backlog worked.
--
-- media where the gps data is missing or invalid are excluded, as are those that
-- perfectly match their location - there is nothing to correct in either.
--
-- reads media.media rather than media.media_exif_gps, which would otherwise be the
-- natural source: that file drops its view on every deploy, and the drop fails
-- once another view depends on it.
CREATE OR REPLACE VIEW media.media_inaccurate_location AS
    SELECT
        m.id AS media_id,
        m.exif_latitude,
        m.exif_longitude,
        l.id AS mapped_location_id,
        l.latitude AS mapped_latitude,
        l.longitude AS mapped_longitude
    FROM media.media m
    LEFT OUTER JOIN media.location l
        ON l.id = m.location_id
    WHERE
        (
            m.exif_latitude IS NOT NULL
            AND
            m.exif_latitude != 0
        )
        AND
        (
            m.exif_longitude IS NOT NULL
            AND
            m.exif_longitude != 0
        )
        AND (
            l.id IS NULL
            OR
            m.exif_latitude != l.latitude
            OR
            m.exif_longitude != l.longitude
        );

GRANT SELECT
ON media.media_inaccurate_location
TO maw_media;
