-- decides about a file the api has hashed: whether it is kept, or the same person has it in this
-- category already.  without a hash the file was not there, or not whole, and is refused.
--
-- one that is kept gets its first task in media.processing_task, which the rest follows from.
--
-- the status it then has.  for anything but 'received' the api deletes the file.  null when it was
-- not being checked: thrown away meanwhile, or done already.
CREATE OR REPLACE FUNCTION media.finish_upload
(
    _upload_id UUID,
    _sha256 BYTEA
)
RETURNS TEXT
AS $$
DECLARE
    _status TEXT;
BEGIN
    -- so that the same file sent twice at once is decided in turn, rather than one of the two
    -- failing on the unique index
    PERFORM 1
    FROM media.user u
    WHERE u.id = (SELECT up.user_id FROM media.upload up WHERE up.id = _upload_id)
    FOR NO KEY UPDATE;

    UPDATE media.upload up
    SET sha256 = _sha256,
        status = CASE
            WHEN _sha256 IS NULL THEN 'refused'
            WHEN EXISTS
            (
                SELECT 1
                FROM media.upload o
                WHERE o.user_id = up.user_id
                    AND o.category_id = up.category_id
                    AND o.sha256 = _sha256
                    AND o.status = 'received'
            )
            THEN 'duplicate'
            ELSE 'received'
        END,
        reason = CASE WHEN _sha256 IS NULL THEN 'incomplete' END,
        modified = NOW()
    WHERE up.id = _upload_id
        AND up.status = 'checking'
    RETURNING up.status INTO _status;

    IF _status = 'received' THEN
        INSERT INTO media.processing_task (upload_id, user_id, stage)
        SELECT up.id, up.user_id, 1
        FROM media.upload up
        WHERE up.id = _upload_id;
    END IF;

    RETURN _status;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.finish_upload
    TO maw_media;
