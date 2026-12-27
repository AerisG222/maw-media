-- the categories where a gps override stands in for a location the file recorded
-- itself, and how far it moved the photos - for whoever has gps:edit to find overrides that
-- were never meant.
--
-- bulk edit once applied an override to photos its filter was hiding, which were the
-- ones that already had a location.  what that leaves behind is an override on top of
-- a recorded location, often many of them, all sent to the one spot.  an override on
-- a photo that recorded nothing is the ordinary use of one and is not counted.
--
-- how far is what tells the two apart, not how many: most of these categories have
-- every photo overridden, and most of those moved a few meters to tidy up a gps fix.
--
--   with_recorded   media whose file recorded a location
--   overridden      of those, the ones an override moved
--   moved_far       of those, the ones moved more than 500m.  maw-photos-solid marks
--                   the same photos in bulk edit - src/_media/bulk-edit/_movedGps.ts
--   spots_before    how many different locations those overridden had recorded, and
--   spots_after     how many they have now.  many before and one after is the bug's
--                   shape; one before is more likely a wrong fix put right on purpose
--
-- 0, 0 is what a camera writes when it has no fix, so it is not a recorded location -
-- as in media.media_inaccurate_location.
--
-- only what the caller can see the location of, through media.user_located_media:
-- anything else could not be opened to be put right.  no rows for anyone
-- without gps:edit.
CREATE OR REPLACE FUNCTION media.get_gps_override_review
(
    _user_id UUID
)
RETURNS TABLE
(
    category_id UUID,
    category_name TEXT,
    category_year SMALLINT,
    category_slug TEXT,
    media_count INTEGER,
    with_recorded INTEGER,
    overridden INTEGER,
    moved_far INTEGER,
    spots_before INTEGER,
    spots_after INTEGER,
    median_meters DOUBLE PRECISION,
    max_meters DOUBLE PRECISION
)
AS $$
BEGIN
    IF NOT media.has_permission(_user_id, 'gps:edit') THEN
        RAISE NOTICE 'not authorized - user % does not have gps:edit', _user_id;
        RETURN;
    END IF;

    RETURN QUERY
    WITH moves AS (
        SELECT
            um.category_id,
            rl.id AS recorded_id,
            ol.id AS override_id,
            -- null unless there is both a recorded location and an override
            media.distance_meters(rl.latitude, rl.longitude, ol.latitude, ol.longitude) AS meters
        FROM media.user_located_media um
        INNER JOIN media.media m
            ON m.id = um.media_id
        LEFT OUTER JOIN media.location rl
            ON rl.id = m.location_id
            AND NOT (rl.latitude = 0 AND rl.longitude = 0)
        LEFT OUTER JOIN media.location ol
            ON ol.id = m.location_override_id
        WHERE um.user_id = _user_id
    )
    SELECT
        c.id,
        c.name,
        c.year,
        c.slug,
        COUNT(*)::INTEGER,
        COUNT(mv.recorded_id)::INTEGER,
        COUNT(mv.meters)::INTEGER,
        (COUNT(*) FILTER (WHERE mv.meters > 500))::INTEGER,
        (COUNT(DISTINCT mv.recorded_id) FILTER (WHERE mv.meters IS NOT NULL))::INTEGER,
        (COUNT(DISTINCT mv.override_id) FILTER (WHERE mv.meters IS NOT NULL))::INTEGER,
        PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY mv.meters),
        MAX(mv.meters)
    FROM moves mv
    INNER JOIN media.category c
        ON c.id = mv.category_id
    GROUP BY c.id
    HAVING COUNT(mv.meters) > 0
    ORDER BY
        COUNT(*) FILTER (WHERE mv.meters > 500) DESC,
        MAX(mv.meters) DESC,
        c.id;
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_gps_override_review
    TO maw_media;
