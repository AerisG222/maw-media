-- how much somebody may upload in all, and how much they have.  every file counts in full, also one
-- that is still arriving, and a copy in another category: that takes no room on the disk while the
-- first is there, but may outlive it.
--
-- allowed_bytes is null for admins, who are held back only by what the disk has left.
CREATE OR REPLACE FUNCTION media.get_upload_allowance
(
    _user_id UUID,
    _default_bytes BIGINT = 0
)
RETURNS TABLE
(
    used_bytes BIGINT,
    allowed_bytes BIGINT
)
AS $$
    SELECT
        (
            SELECT COALESCE(SUM(up.file_size), 0)::BIGINT
            FROM media.upload up
            WHERE up.user_id = _user_id
                AND up.status IN ('uploading', 'checking', 'received')
        ),
        CASE
            WHEN media.get_is_admin(_user_id) THEN NULL
            ELSE COALESCE(
                (SELECT u.upload_allowance_bytes FROM media.user u WHERE u.id = _user_id),
                _default_bytes)
        END;
$$ LANGUAGE sql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_upload_allowance
    TO maw_media;
