-- what the archive-uploads job is to copy, and what to write down beside each, so that the copies make
-- sense without this database.  see views/media.upload_to_archive.sql for which they are.
--
-- what went wrong before comes last, so that it does not keep the others waiting.
CREATE OR REPLACE FUNCTION media.get_uploads_to_archive()
RETURNS TABLE
(
    id UUID,
    user_id UUID,
    user_name TEXT,
    media_id UUID,
    category_id UUID,
    category_name TEXT,
    category_year SMALLINT,
    file_name TEXT,
    file_size BIGINT,
    file_modified TIMESTAMPTZ,
    sha256 BYTEA,
    created TIMESTAMPTZ
)
AS $$
    SELECT
        a.id,
        a.user_id,
        u.name,
        a.media_id,
        a.category_id,
        c.name,
        c.year,
        a.file_name,
        a.file_size,
        a.file_modified,
        a.sha256,
        a.created
    FROM media.upload_to_archive a
    INNER JOIN media.category c
        ON c.id = a.category_id
    INNER JOIN media.user u
        ON u.id = a.user_id
    ORDER BY
        a.archive_error IS NOT NULL,
        a.since,
        a.id;
$$ LANGUAGE sql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_uploads_to_archive
    TO maw_media;
