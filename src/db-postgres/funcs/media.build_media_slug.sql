-- the part of a photo's address that names it, from the name of its file.  not unique by itself:
-- media.publish_media sees to that.
CREATE OR REPLACE FUNCTION media.build_media_slug
(
    _media_id UUID
)
RETURNS TEXT
AS $$
BEGIN
    RETURN media.build_place_slug
    (
        COALESCE
        (
            (
                SELECT REGEXP_REPLACE(REGEXP_REPLACE(f.path, '^.*/', ''), '\.[^.]*$', '')
                FROM media.file f
                INNER JOIN media.scale s
                    ON s.id = f.scale_id
                WHERE f.media_id = _media_id
                ORDER BY
                    -- the original, if it is there: it has the name it was given
                    s.code <> 'src',
                    f.path
                LIMIT 1
            ),
            ''
        ),
        _media_id
    );
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.build_media_slug
    TO maw_media;
