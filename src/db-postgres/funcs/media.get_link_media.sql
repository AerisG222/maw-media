-- the photos and videos a view only link shows, a row for each file, in the order of
-- media.get_category_media.
--
-- never the originals.  file_path is left out too, as the name of a file can say more than the
-- photo does: a link asks for its files by id, through media.get_link_file.
CREATE OR REPLACE FUNCTION media.get_link_media
(
    _link_id UUID
)
RETURNS TABLE
(
    media_id UUID,
    media_type TEXT,
    file_id UUID,
    file_type TEXT,
    file_scale TEXT
)
AS $$
BEGIN
    RETURN QUERY
    -- settled before the files are joined, for the reason media.get_category_media gives
    WITH shown AS MATERIALIZED
    (
        SELECT
            lm.media_id,
            lm.media_slug,
            m.created
        FROM media.link_media lm
        INNER JOIN media.media m
            ON m.id = lm.media_id
        WHERE lm.link_id = _link_id
    )
    SELECT
        md.media_id,
        md.media_type,
        md.file_id,
        md.file_type,
        md.file_scale
    FROM shown s
    INNER JOIN media.media_detail md
        ON md.media_id = s.media_id
    WHERE md.file_scale <> 'src'
    ORDER BY
        s.created,
        s.media_slug;
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_link_media
    TO maw_media;
