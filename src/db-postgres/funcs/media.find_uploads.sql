-- what to do with files somebody is about to send to a category, so that nothing is sent twice.
-- _files is a list of { name, size, modified, sha256 }, the hash in hex, or null where working it
-- out would take the browser too long.  one answer for each, by its place in the list:
--
--   send        it is new
--   resume      part of it arrived before: carry on with upload_id
--   here        they have it in this category
--   unfiled     they have it, as media_id, in no category: it was taken out of one, or declined
--   elsewhere   they have it in the category named
--               media_id is given where it is a photo by now, and can_move where they may have
--               media.move_category_media bring it here instead
--   maybe       they have one of that name and size in the category named.  no hash was given to
--               tell whether it is the same
--
-- about their own files only.  telling somebody that another person has a file would let anybody
-- find out by trying.
--
-- only a hint: media.finish_upload decides, by a hash worked out here.
-- 2026-12-31 - add media_id and can_move to return
DROP FUNCTION IF EXISTS media.find_uploads(UUID, UUID, JSONB);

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
    category_name TEXT,
    media_id UUID,
    can_move BOOLEAN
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
            up.media_id,
            CASE
                WHEN up.status = 'received'
                    AND up.sha256 = f.sha256
                    -- as in media.get_unfiled_media
                    AND EXISTS (SELECT 1 FROM media.media m WHERE m.id = up.media_id AND m.owner_id = _user_id)
                    AND NOT EXISTS (SELECT 1 FROM media.category_media cm WHERE cm.media_id = up.media_id)
                    AND NOT EXISTS (SELECT 1 FROM media.category_submission s WHERE s.media_id = up.media_id AND s.declined_at IS NULL)
                    THEN 'unfiled'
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
            ARRAY_POSITION(ARRAY['here', 'resume', 'unfiled', 'elsewhere', 'maybe'], fo.answer),
            -- of those that may be it, one in this category says more
            fo.category_id = _category_id DESC,
            fo.id
    )
    SELECT
        f.file_index,
        COALESCE(b.answer, 'send'),
        b.id,
        b.category_id,
        c.name,
        b.media_id,
        COALESCE
        (
            b.answer = 'elsewhere'
            AND EXISTS
            (
                SELECT 1
                FROM media.category_media cm
                INNER JOIN media.media m
                    ON m.id = cm.media_id
                WHERE cm.media_id = b.media_id
                    AND cm.category_id = b.category_id
                    AND (m.owner_id = _user_id OR media.get_is_admin(_user_id))
            )
            AND media.can_approve_media(_user_id, b.category_id)
            AND media.can_approve_media(_user_id, _category_id),
            FALSE
        )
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
