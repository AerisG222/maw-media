-- what the archive-uploads job is to copy.  see views/media.upload_to_archive.sql for which they are.
--
-- what went wrong before comes last, so that it does not keep the others waiting.
CREATE OR REPLACE FUNCTION media.get_uploads_to_archive()
RETURNS TABLE
(
    id UUID,
    user_id UUID,
    media_id UUID,
    file_name TEXT,
    file_size BIGINT,
    sha256 BYTEA
)
AS $$
    SELECT
        a.id,
        a.user_id,
        a.media_id,
        a.file_name,
        a.file_size,
        a.sha256
    FROM media.upload_to_archive a
    ORDER BY
        a.archive_error IS NOT NULL,
        a.since,
        a.id;
$$ LANGUAGE sql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_uploads_to_archive
    TO maw_media;
