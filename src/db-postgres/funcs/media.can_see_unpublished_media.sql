-- whether somebody may see a photo that media.user_media does not show them:
--
--   it is theirs, wherever it is or is not
--   it was added to a category and is not in it, and they are who decides about it
--
-- asked only after media.user_media has said no, as media.get_media_file runs for every thumbnail.
CREATE OR REPLACE FUNCTION media.can_see_unpublished_media
(
    _user_id UUID,
    _media_id UUID
)
RETURNS BOOLEAN
AS $$
BEGIN
    RETURN EXISTS (SELECT 1 FROM media.user u WHERE u.id = _user_id AND u.disabled_at IS NULL)
        AND
        (
            EXISTS
            (
                SELECT 1
                FROM media.media m
                WHERE m.id = _media_id
                    AND m.owner_id = _user_id
            )
            OR EXISTS
            (
                SELECT 1
                FROM media.category_submission s
                WHERE s.media_id = _media_id
                    AND media.can_approve_media(_user_id, s.category_id)
            )
        );
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.can_see_unpublished_media
    TO maw_media;
