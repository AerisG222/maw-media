-- the landmarks each media shows: the one definition of that rule, read by both
-- media.get_media_landmarks (a media's list) and media.get_landmark_title (may
-- this caller open that landmark's summary).  one view so the two can never
-- disagree: a summary is reachable exactly when its landmark is listed on a
-- media the caller can see.
--
-- a media shows a landmark when:
--   - the landmark was found by the lookup of the media's cell - the coordinate
--     rounded to three places, as media.get_landmark_cells_to_lookup forms it;
--   - it stands within 250m of the media's own coordinate.  the cell was searched
--     at 320m from its centre, so that covers 250m from anywhere in it;
--   - it is not hidden (media.landmark_shown);
--   - it stood when the media was taken (media.landmark_existed), on the utc day
--     of media.created.
--
-- the location is media.media_location's, so an operator's override decides
-- where a media was taken here as everywhere else.  no access rule: every caller
-- applies media.user_media, as every read path does.
--
-- created after the functions it calls, so it is queued in deploy.sh among them.
--
-- see docs/landmarks.md
CREATE OR REPLACE VIEW media.media_landmark AS
    SELECT
        ml.media_id,
        lm.wikidata_id AS landmark_id,
        lm.title,
        d.distance_meters,
        media.bearing_degrees(loc.latitude, loc.longitude, lm.latitude, lm.longitude) AS bearing_degrees
    FROM media.media_location ml
    INNER JOIN media.media m
        ON m.id = ml.media_id
    INNER JOIN media.location loc
        ON loc.id = ml.location_id
    INNER JOIN media.landmark_cell_landmark lcl
        ON lcl.cell_latitude = ROUND(loc.latitude, 3)
        AND lcl.cell_longitude = ROUND(loc.longitude, 3)
    INNER JOIN media.landmark lm
        ON lm.wikidata_id = lcl.landmark_id
    INNER JOIN media.landmark_shown s
        ON s.landmark_id = lm.wikidata_id
    CROSS JOIN LATERAL (
        SELECT media.distance_meters(loc.latitude, loc.longitude, lm.latitude, lm.longitude) AS distance_meters
    ) d
    WHERE d.distance_meters <= 250
        AND media.landmark_existed(
            lm.began,
            lm.began_precision,
            lm.ended,
            lm.ended_precision,
            (m.created AT TIME ZONE 'UTC')::DATE
        );

GRANT SELECT
ON media.media_landmark
TO maw_media;
