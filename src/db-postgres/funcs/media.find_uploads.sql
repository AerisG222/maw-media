-- what to do with files somebody is about to send to a category, so that nothing is sent twice.
-- _files is a list of { name, size, modified, sha256 }, the hash in hex, or null where working it
-- out would take the browser too long.  one answer for each, by its place in the list:
--
--   send        it is new
--   resume      part of it arrived before: carry on with upload_id
--   here        they have it in this category
--   elsewhere   they have it in the category named
--   maybe       they have one of that name and size in the category named.  no hash was given to
--               tell whether it is the same
--
-- about their own files only.  telling somebody that another person has a file would let anybody
-- find out by trying.
--
-- only a hint: media.finish_upload decides, by a hash worked out here.
CREATE OR REPLACE FUNCTION media.find_uploads
(
    _user_id UUID,
    _category_id UUID,
    _files JSONB
)
RETURNS TABLE
(
    file_index INTEGER,
    answer TEXT,
    upload_id UUID,
    category_id UUID,
    category_name TEXT
)
AS $$
    WITH files AS
    (
        SELECT
            (f.n - 1)::INTEGER AS file_index,
            f.file->>'name' AS name,
            (f.file->>'size')::BIGINT AS size,
            (f.file->>'modified')::TIMESTAMPTZ AS modified,
            DECODE(f.file->>'sha256', 'hex') AS sha256
        FROM JSONB_ARRAY_ELEMENTS(_files) WITH ORDINALITY AS f(file, n)
    ),
    found AS
    (
        SELECT
            f.file_index,
            up.id,
            up.category_id,
            CASE
                WHEN up.status = 'received' AND up.sha256 = f.sha256
                    THEN CASE WHEN up.category_id = _category_id THEN 'here' ELSE 'elsewhere' END
                WHEN up.status IN ('uploading', 'checking')
                    AND up.category_id = _category_id
                    AND up.file_name = f.name
                    AND up.file_size = f.size
                    AND up.file_modified IS NOT DISTINCT FROM f.modified
                    THEN CASE WHEN up.status = 'checking' THEN 'here' ELSE 'resume' END
                WHEN up.status = 'received'
                    AND f.sha256 IS NULL
                    AND up.file_name = f.name
                    AND up.file_size = f.size
                    THEN 'maybe'
            END AS answer
        FROM files f
        INNER JOIN media.upload up
            ON up.user_id = _user_id
            AND (up.sha256 = f.sha256 OR up.file_name = f.name)
    ),
    best AS
    (
        SELECT DISTINCT ON (fo.file_index)
            fo.*
        FROM found fo
        WHERE fo.answer IS NOT NULL
        ORDER BY
            fo.file_index,
            ARRAY_POSITION(ARRAY['here', 'resume', 'elsewhere', 'maybe'], fo.answer),
            -- of those that may be it, one in this category says more
            fo.category_id = _category_id DESC,
            fo.id
    )
    SELECT
        f.file_index,
        COALESCE(b.answer, 'send'),
        b.id,
        b.category_id,
        c.name
    FROM files f
    LEFT OUTER JOIN best b
        ON b.file_index = f.file_index
    LEFT OUTER JOIN media.category c
        ON c.id = b.category_id
    ORDER BY f.file_index;
$$ LANGUAGE sql STABLE;

GRANT EXECUTE
    ON FUNCTION media.find_uploads
    TO maw_media;
