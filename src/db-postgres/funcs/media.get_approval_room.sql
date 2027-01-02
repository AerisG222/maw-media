-- how many more photos somebody can have waiting for approval, so that nobody can flood a queue.  the one
-- place the limit is.
--
-- a file they uploaded for approval takes its place from the start, rather than once it is a photo: it
-- would otherwise be refused after all of it was sent.  one that could not be made into anything keeps its
-- place until it is discarded, as it can be tried again.
--
-- a photo somebody has decided about takes none, nor does what goes to a category without being asked about.
CREATE OR REPLACE FUNCTION media.get_approval_room
(
    _user_id UUID
)
RETURNS INTEGER
AS $$
BEGIN
    RETURN 1000
        -
        (
            SELECT COUNT(1)
            FROM media.category_submission s
            WHERE s.submitted_by = _user_id
                AND s.declined_at IS NULL
        )
        -
        (
            SELECT COALESCE(SUM(u.files), 0)
            FROM
            (
                SELECT
                    up.category_id,
                    COUNT(1) AS files
                FROM media.upload up
                WHERE up.user_id = _user_id
                    AND up.media_id IS NULL
                    AND up.status IN ('uploading', 'checking', 'received')
                GROUP BY up.category_id
                -- keeps what is asked below to once for each category, rather than for each file
                OFFSET 0
            ) u
            WHERE media.get_add_media_mode(_user_id, u.category_id) = 'submit'
        );
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_approval_room
    TO maw_media;
