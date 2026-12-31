-- notes how much of a file has arrived, and has it checked once that is all of it.  the status it
-- then has, or null when it is not the caller's, or was not being uploaded.
CREATE OR REPLACE FUNCTION media.set_upload_progress
(
    _user_id UUID,
    _upload_id UUID,
    _received_bytes BIGINT
)
RETURNS TEXT
AS $$
    UPDATE media.upload up
    SET received_bytes = _received_bytes,
        status = CASE WHEN _received_bytes = up.file_size THEN 'checking' ELSE up.status END,
        modified = NOW()
    WHERE up.id = _upload_id
        AND up.user_id = _user_id
        AND up.status = 'uploading'
    RETURNING up.status;
$$ LANGUAGE sql;

GRANT EXECUTE
    ON FUNCTION media.set_upload_progress
    TO maw_media;
