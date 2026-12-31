-- throws away something the caller uploaded, whole or not, as long as nothing was made of it.  the
-- api then deletes the file.  false when it is not theirs, is a photo by now, or is gone.
CREATE OR REPLACE FUNCTION media.delete_upload
(
    _user_id UUID,
    _upload_id UUID
)
RETURNS BOOLEAN
AS $$
BEGIN
    DELETE FROM media.upload up
    WHERE up.id = _upload_id
        AND up.user_id = _user_id
        AND up.media_id IS NULL;

    RETURN FOUND;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.delete_upload
    TO maw_media;
