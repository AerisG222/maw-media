-- the state of the data, for an admin: how much there is, how big it is, and how
-- much work is still waiting on the background jobs.
--
-- library wide and live - unlike media.get_stats, which reads the materialized
-- media.category_stats - so it is right the moment an upload or a job finishes.
--
-- the backlogs are counted by asking what the jobs themselves ask, rather than by
-- restating their rules here: a LIMIT of NULL is no limit, so
-- media.get_landmark_cells_to_lookup and media.get_landmark_classes_to_fetch count
-- in full, and media.get_locations_without_metadata has none to begin with.
-- media.get_inaccurate_locations always stops at 200, so its rule is counted from
-- media.media_inaccurate_location, the view it reads.
--
--   locations.awaiting_geocode   every one is a paid google lookup on the next runs
--   locations.unused             no media refers to them, by gps or by override
--   locations.last_geocoded      )
--   landmarks.last_looked_up     ) when a job last got something done - a backlog
--                                ) with an old date is a job that has stopped
--   landmark_areas               ~100m cells (docs/landmarks.md); total is those
--                                holding media, and is looked_up + failed + never_tried
--   landmark_areas.due_now       what the next passes will try: never tried, and
--                                failed ones whose backoff has passed.  routine
--                                refreshes of old areas are not a backlog
--   landmark_areas.media_waiting media in an area never tried
--   database.tables.rows         postgres' estimate, null before its first analyze
--
-- how many media show a landmark is deliberately missing: media.media_landmark
-- measures every candidate for every media, which took 3s with a sixth of the
-- areas looked up, against about half a second for everything here.
--
-- jsonb rather than columns: the sections nest and some are lists.  the shape is
-- MawMedia.Models.AdminSummary, which refuses to load if a key is missing.
--
-- admin only; anyone else gets null.
CREATE OR REPLACE FUNCTION media.get_admin_summary
(
    _user_id UUID
)
RETURNS JSONB
AS $$
DECLARE
    -- an instant as nodatime reads one, whatever the session's time zone
    _instant CONSTANT TEXT := 'YYYY-MM-DD"T"HH24:MI:SS"Z"';
BEGIN
    IF NOT (SELECT * FROM media.get_is_admin(_user_id)) THEN
        RAISE NOTICE 'not authorized - user % is not an admin!', _user_id;
        RETURN NULL;
    END IF;

    RETURN jsonb_build_object(
        'library', (
            SELECT jsonb_build_object(
                'categories', (SELECT COUNT(*) FROM media.category),
                'media', COUNT(*),
                'media_without_category', COUNT(*) FILTER (WHERE NOT EXISTS (
                    SELECT 1
                    FROM media.category_media cm
                    WHERE cm.media_id = m.id
                )),
                'media_without_location', COUNT(*) FILTER (
                    WHERE COALESCE(m.location_override_id, m.location_id) IS NULL
                ),
                'media_with_location_override', COUNT(m.location_override_id),
                'types', (
                    SELECT COALESCE(jsonb_agg(to_jsonb(x) ORDER BY x.type), '[]')
                    FROM (
                        SELECT
                            t.code AS type,
                            COUNT(*) AS media,
                            COALESCE(SUM(mt.duration::DOUBLE PRECISION), 0) AS duration
                        FROM media.media mt
                        INNER JOIN media.type t
                            ON t.id = mt.type_id
                        GROUP BY t.code
                    ) x
                )
            )
            FROM media.media m
        ),

        'files', (
            WITH scales AS (
                SELECT
                    s.code AS scale,
                    COUNT(*) AS files,
                    COALESCE(SUM(f.bytes), 0) AS bytes
                FROM media.file f
                INNER JOIN media.scale s
                    ON s.id = f.scale_id
                GROUP BY s.code
            )
            SELECT jsonb_build_object(
                'files', COALESCE(SUM(s.files), 0),
                'bytes', COALESCE(SUM(s.bytes), 0),
                'scales', COALESCE(jsonb_agg(to_jsonb(s) ORDER BY s.bytes DESC, s.scale), '[]')
            )
            FROM scales s
        ),

        'locations', (
            SELECT jsonb_build_object(
                'total', COUNT(*),
                -- subtracted from one pass over the media: neither column has an
                -- index of its own, so asking per location scans the library each time
                'unused', COUNT(*) - (
                    SELECT COUNT(*)
                    FROM (
                        SELECT m.location_id FROM media.media m WHERE m.location_id IS NOT NULL
                        UNION
                        SELECT m.location_override_id FROM media.media m WHERE m.location_override_id IS NOT NULL
                    ) used
                ),
                'awaiting_geocode', (
                    SELECT COUNT(*) FROM media.get_locations_without_metadata(_user_id)
                ),
                'geocoded_without_place', COUNT(*) FILTER (
                    WHERE l.lookup_date IS NOT NULL AND l.place_id IS NULL
                ),
                'media_awaiting_correction', (
                    SELECT COUNT(*) FROM media.media_inaccurate_location
                ),
                'places', (SELECT COUNT(*) FROM media.place),
                'points_of_interest', (SELECT COUNT(*) FROM media.point_of_interest),
                'last_geocoded', to_char(MAX(l.lookup_date) AT TIME ZONE 'UTC', _instant)
            )
            FROM media.location l
        ),

        'landmarks', (
            SELECT jsonb_build_object(
                'total', COUNT(*),
                'shown', (SELECT COUNT(*) FROM media.landmark_shown),
                'types', (SELECT COUNT(DISTINCT class_id) FROM media.landmark_landmark_class),
                'types_awaiting_fetch', (
                    SELECT COUNT(*) FROM media.get_landmark_classes_to_fetch(_user_id, NULL)
                ),
                'last_looked_up', (
                    SELECT to_char(MAX(looked_up) AT TIME ZONE 'UTC', _instant)
                    FROM media.landmark_cell
                )
            )
            FROM media.landmark
        ),

        -- the cells as media.get_landmark_cells_to_lookup forms them
        'landmark_areas', (
            WITH cells AS (
                SELECT
                    ROUND(l.latitude, 3) AS lat,
                    ROUND(l.longitude, 3) AS lon,
                    COUNT(*) AS media
                FROM media.media_location ml
                INNER JOIN media.location l
                    ON l.id = ml.location_id
                WHERE NOT (l.latitude = 0 AND l.longitude = 0)
                GROUP BY 1, 2
            )
            SELECT jsonb_build_object(
                'total', COUNT(*),
                'looked_up', COUNT(*) FILTER (WHERE lc.attempts = 0),
                'failed', COUNT(*) FILTER (WHERE lc.attempts > 0),
                'never_tried', COUNT(*) FILTER (WHERE lc.cell_latitude IS NULL),
                'due_now', (
                    SELECT COUNT(*) FROM media.get_landmark_cells_to_lookup(_user_id, NULL, NULL)
                ),
                'media_waiting', COALESCE(SUM(c.media) FILTER (WHERE lc.cell_latitude IS NULL), 0)
            )
            FROM cells c
            LEFT OUTER JOIN media.landmark_cell lc
                ON lc.cell_latitude = c.lat
                AND lc.cell_longitude = c.lon
        ),

        'people', (
            SELECT jsonb_build_object(
                'named', COUNT(p.name),
                -- neither named nor set aside with a status: still to be triaged
                'unnamed', COUNT(*) FILTER (WHERE p.name IS NULL AND p.status_code IS NULL),
                'set_aside', COUNT(p.status_code),
                'faces', (SELECT COUNT(*) FROM media.face),
                'faces_unassigned', (SELECT COUNT(*) FROM media.face WHERE person_id IS NULL)
            )
            FROM media.person p
        ),

        'activity', jsonb_build_object(
            'users', (SELECT COUNT(*) FROM media.user),
            'comments', (SELECT COUNT(*) FROM media.comment),
            'favorite_media', (SELECT COUNT(*) FROM media.favorite),
            'favorite_categories', (SELECT COUNT(*) FROM media.category_favorite)
        ),

        'database', jsonb_build_object(
            'bytes', pg_database_size(current_database()),
            'tables', (
                SELECT COALESCE(jsonb_agg(to_jsonb(x) ORDER BY x.bytes DESC, x.name), '[]')
                FROM (
                    -- with indexes and toast; materialized views take space too
                    SELECT
                        c.relname AS name,
                        pg_total_relation_size(c.oid) AS bytes,
                        CASE WHEN c.reltuples >= 0 THEN c.reltuples::BIGINT END AS rows
                    FROM pg_catalog.pg_class c
                    WHERE c.relnamespace = 'media'::regnamespace
                        AND c.relkind IN ('r', 'm')
                ) x
            )
        )
    );
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_admin_summary
    TO maw_media;
