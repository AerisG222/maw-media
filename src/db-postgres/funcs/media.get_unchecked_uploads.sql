-- files that are whole and not hashed yet, for the api to do.  small ones first, as one of 20 GB
-- takes minutes.
CREATE OR REPLACE FUNCTION media.get_unchecked_uploads()
RETURNS TABLE
(
    id UUID,
    user_id UUID,
    file_size BIGINT
)
AS $$
    SELECT up.id, up.user_id, up.file_size
    FROM media.upload up
    WHERE up.status = 'checking'
    ORDER BY up.file_size, up.id;
$$ LANGUAGE sql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_unchecked_uploads
    TO maw_media;
