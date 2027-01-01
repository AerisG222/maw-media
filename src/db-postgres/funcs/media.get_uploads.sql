-- what somebody uploaded that nothing was made of yet, or one of them whatever became of it.
--
-- by its id an admin can have anybody's, and whoever decides about a category can have those of
-- the photos waiting for it, to look at the original first.  not once they have decided: it says
-- where the photo was taken and more, which the category may show to nobody.
--
-- processing is how the first of the work on it stands, which makes it show: a status of
-- media.processing_task, or null before it is all here.
-- 2027-01-01 - add processing to return
DROP FUNCTION IF EXISTS media.get_uploads(UUID, UUID);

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
    created TIMESTAMPTZ,
    processing TEXT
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
        up.created,
        t.status
    FROM media.upload up
    INNER JOIN media.category c
        ON c.id = up.category_id
    LEFT OUTER JOIN media.processing_task t
        ON t.upload_id = up.id
        AND t.stage = 1
    WHERE
        (
            _upload_id IS NULL
            AND up.user_id = _user_id
            AND up.media_id IS NULL
        )
        OR
        (
            up.id = _upload_id
            AND
            (
                up.user_id = _user_id
                OR media.get_is_admin(_user_id)
                OR EXISTS
                (
                    SELECT 1
                    FROM media.category_submission s
                    WHERE s.media_id = up.media_id
                        AND s.declined_at IS NULL
                        AND media.can_approve_media(_user_id, s.category_id)
                )
            )
        )
    ORDER BY up.created DESC, up.id DESC;
$$ LANGUAGE sql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_uploads
    TO maw_media;
