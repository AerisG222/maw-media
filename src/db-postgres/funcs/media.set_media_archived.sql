-- the original of a media is on aws now, called _key in the bucket, or it is not, for the reason given.
-- false when it was there already, or there is no such media.
--
-- for the archive-uploads job, and for the publisher.  modified stays as it is: nobody who looks at the
-- media sees any of this
CREATE OR REPLACE FUNCTION media.set_media_archived
(
    _media_id UUID,
    _key TEXT,
    _error TEXT
)
RETURNS BOOLEAN
AS $$
BEGIN
    UPDATE media.media m
    SET archived = CASE WHEN _key IS NOT NULL THEN NOW() END,
        archive_key = _key,
        archive_error = _error
    WHERE m.id = _media_id
        AND m.archived IS NULL;

    RETURN FOUND;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.set_media_archived
    TO maw_media;
