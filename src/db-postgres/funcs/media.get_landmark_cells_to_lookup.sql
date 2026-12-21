-- the landmark worker's next batch: which cells to look up, in order.
--
-- worked out from the media each time rather than kept as a queue, so a new
-- upload is in the next batch with nothing to keep in step - the same reason
-- media.get_inaccurate_locations reads from the media.  a cell is a coordinate
-- rounded to three places; one lookup from its centre answers every location in
-- it (docs/landmarks.md, "Cells, not locations").
--
-- in tiers:
--   1. cells never tried;
--   2. failed cells whose backoff has passed;
--   3. cells last looked up more than _refresh_after ago - only reached once
--      there is nothing new or failed to fill the batch, so a refresh never
--      delays a new upload.
--
-- within a tier the order is deliberately unspecified.  every cell is one
-- request whatever it holds, and ordering by how much was photographed would put
-- the most personal places - home first - at the top of wikimedia's request log
-- for no benefit: the whole backfill is about a day either way.
--
-- 0,0 is excluded, as media.get_inaccurate_locations excludes it: it is a camera
-- with no fix, not a photograph from the gulf of guinea.
CREATE OR REPLACE FUNCTION media.get_landmark_cells_to_lookup
(
    _user_id UUID,
    _limit INTEGER,
    _refresh_after INTERVAL
)
RETURNS TABLE
(
    cell_latitude NUMERIC(5, 3),
    cell_longitude NUMERIC(6, 3)
)
AS $$
#variable_conflict use_column
BEGIN
    IF NOT (SELECT * FROM media.get_is_admin(_user_id)) THEN
        RAISE NOTICE 'not authorized - user % is not an admin!', _user_id;
        RETURN;
    END IF;

    RETURN QUERY
    WITH cells AS (
        SELECT DISTINCT
            ROUND(l.latitude, 3)::NUMERIC(5, 3) AS lat,
            ROUND(l.longitude, 3)::NUMERIC(6, 3) AS lon
        FROM media.media_location ml
        INNER JOIN media.location l
            ON l.id = ml.location_id
        WHERE NOT (l.latitude = 0 AND l.longitude = 0)
    ),
    queued AS (
        SELECT
            c.lat,
            c.lon,
            CASE
                WHEN lc.cell_latitude IS NULL THEN 1
                WHEN lc.attempts > 0 THEN
                    CASE WHEN lc.next_attempt <= NOW() THEN 2 END
                WHEN lc.looked_up < NOW() - _refresh_after THEN 3
            END AS priority
        FROM cells c
        LEFT OUTER JOIN media.landmark_cell lc
            ON lc.cell_latitude = c.lat
            AND lc.cell_longitude = c.lon
    )
    SELECT q.lat, q.lon
    FROM queued q
    WHERE q.priority IS NOT NULL
    ORDER BY q.priority
    LIMIT _limit;
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_landmark_cells_to_lookup
    TO maw_media;
