-- what the camera wrote about one media.  without where it was, for a caller its category
-- hides that from - see media.user_located_media.
CREATE OR REPLACE FUNCTION media.get_metadata
(
    _user_id UUID,
    _media_id UUID
)
RETURNS TABLE
(
    metadata JSONB
)
AS $$
BEGIN
    RETURN QUERY
    SELECT
        CASE
            WHEN EXISTS
            (
                SELECT 1
                FROM media.user_located_media ulm
                WHERE ulm.media_id = _media_id
                    AND ulm.user_id = _user_id
            )
            THEN shown.metadata
            ELSE media.strip_locations(shown.metadata)
        END AS metadata
    FROM media.media m
    INNER JOIN media.user_media um
        ON um.media_id = m.id
    CROSS JOIN LATERAL
    (
        SELECT m.metadata - ARRAY['SourceFile', 'ExifTool', 'File', 'MPF', 'JFIF', 'ICC_Profile', 'XMP'] AS metadata
    ) shown
    WHERE
        um.media_id = _media_id
        AND
        um.user_id = _user_id;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_metadata
    TO maw_media;
