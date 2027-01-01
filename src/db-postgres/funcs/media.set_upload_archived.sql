-- there is a second copy of an uploaded file now, or there is not, for the reason given.  false when it
-- has one already, or is gone.
CREATE OR REPLACE FUNCTION media.set_upload_archived
(
    _upload_id UUID,
    _error TEXT = NULL
)
RETURNS BOOLEAN
AS $$
BEGIN
    UPDATE media.upload up
    SET archived = CASE WHEN _error IS NULL THEN NOW() END,
        archive_error = _error
    WHERE up.id = _upload_id
        AND up.archived IS NULL;

    RETURN FOUND;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.set_upload_archived
    TO maw_media;
