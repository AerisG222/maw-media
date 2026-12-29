-- where a file is, if a view only link shows it, and null if not.
--
-- asked for every file and not cached, so that turning a link off stops it at once.  it starts
-- from one file and one link, both by primary key
CREATE OR REPLACE FUNCTION media.get_link_file
(
    _link_id UUID,
    _file_id UUID
)
RETURNS TEXT
AS $$
BEGIN
    RETURN
    (
        SELECT fd.file_path
        FROM media.file_detail fd
        WHERE fd.file_id = _file_id
            AND fd.file_scale <> 'src'
            AND EXISTS
            (
                SELECT 1
                FROM media.link_media lm
                WHERE lm.link_id = _link_id
                    AND lm.media_id = fd.media_id
            )
    );
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_link_file
    TO maw_media;
