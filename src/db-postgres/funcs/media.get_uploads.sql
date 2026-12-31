-- what somebody uploaded that nothing was made of yet, or one of them whatever became of it.  an
-- admin can have anybody's by its id.
CREATE OR REPLACE FUNCTION media.get_uploads
(
    _user_id UUID,
    _upload_id UUID = NULL
)
RETURNS TABLE
(
    id UUID,
    user_id UUID,
    category_id UUID,
    category_name TEXT,
    status TEXT,
    reason TEXT,
    file_name TEXT,
    file_size BIGINT,
    file_modified TIMESTAMPTZ,
    received_bytes BIGINT,
    created TIMESTAMPTZ
)
AS $$
    SELECT
        up.id,
        up.user_id,
        up.category_id,
        c.name,
        up.status,
        up.reason,
        up.file_name,
        up.file_size,
        up.file_modified,
        up.received_bytes,
        up.created
    FROM media.upload up
    INNER JOIN media.category c
        ON c.id = up.category_id
    WHERE
        (
            _upload_id IS NULL
            AND up.user_id = _user_id
            AND up.media_id IS NULL
        )
        OR
        (
            up.id = _upload_id
            AND (up.user_id = _user_id OR media.get_is_admin(_user_id))
        )
    ORDER BY up.created DESC, up.id DESC;
$$ LANGUAGE sql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_uploads
    TO maw_media;
