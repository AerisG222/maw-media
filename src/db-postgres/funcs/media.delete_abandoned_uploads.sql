-- forgets files nobody has added to since a while ago, and says which, for the api to delete what
-- had arrived.
CREATE OR REPLACE FUNCTION media.delete_abandoned_uploads
(
    _before TIMESTAMPTZ
)
RETURNS TABLE
(
    id UUID,
    user_id UUID
)
AS $$
    DELETE FROM media.upload up
    WHERE up.status = 'uploading'
        AND up.modified < _before
    RETURNING up.id, up.user_id;
$$ LANGUAGE sql;

GRANT EXECUTE
    ON FUNCTION media.delete_abandoned_uploads
    TO maw_media;
