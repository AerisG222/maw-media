CREATE OR REPLACE FUNCTION media.get_inaccurate_locations
(
    _user_id UUID
)
RETURNS TABLE
(
    media_id UUID,
    exif_latitude NUMERIC(8,6),
    exif_longitude NUMERIC(9,6),
    mapped_location_id UUID,
    mapped_latitude NUMERIC(8,6),
    mapped_longitude NUMERIC(9,6)
)
AS $$
BEGIN
    IF NOT (SELECT * FROM media.get_is_admin(_user_id)) THEN
        -- Not authorized
        RETURN;
    END IF;

    RETURN QUERY
    -- what counts as inaccurate is media.media_inaccurate_location's to say
    SELECT
        m.media_id,
        m.exif_latitude,
        m.exif_longitude,
        m.mapped_location_id,
        m.mapped_latitude,
        m.mapped_longitude
    FROM media.media_inaccurate_location m
    LIMIT 200;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_inaccurate_locations
    TO maw_media;
