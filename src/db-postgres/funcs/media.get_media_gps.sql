CREATE OR REPLACE FUNCTION media.get_media_gps
(
    _user_id UUID,
    _media_id UUID DEFAULT NULL,
    _category_id UUID DEFAULT NULL
)
RETURNS TABLE
(
    media_id UUID,
    recorded_latitude NUMERIC(8, 6),
    recorded_longitude NUMERIC(9, 6),
    override_latitude NUMERIC(8, 6),
    override_longitude NUMERIC(9, 6)
)
AS $$
BEGIN
    IF _media_id IS NULL AND _category_id IS NULL THEN
        RAISE 'please specify either a media_id or a category_id when calling this function';
    END IF;

    RETURN QUERY
    -- first, and by itself: with everything in one query there are more joins than the planner
    -- will reorder, and it reads every media there is - 49ms for a category, against 4ms
    WITH located AS MATERIALIZED
    (
        -- not media.user_media: a category may hide locations
        SELECT um.media_id
        FROM media.user_located_media um
        WHERE
            um.user_id = _user_id
            AND (_media_id IS NULL OR um.media_id = _media_id)
            AND (_category_id IS NULL OR um.category_id = _category_id)
    )
    SELECT
        gps.media_id,
        gps.recorded_latitude,
        gps.recorded_longitude,
        gps.override_latitude,
        gps.override_longitude
    FROM located
    INNER JOIN media.media_gps gps
        ON gps.media_id = located.media_id
    WHERE
        (
            (
                gps.recorded_latitude IS NOT NULL
                AND gps.recorded_longitude IS NOT NULL
            )
            OR
            (
                gps.override_latitude IS NOT NULL
                AND gps.override_longitude IS NOT NULL
            )
        );
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_media_gps
    TO maw_media;
