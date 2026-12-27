-- 2025-11-04 - add slug to return
DROP FUNCTION IF EXISTS media.get_media;

CREATE OR REPLACE FUNCTION media.get_media
(
    _user_id UUID,
    _media_id UUID,
    _exclude_src_files BOOLEAN = False
)
RETURNS TABLE
(
    category_id UUID,
    category_year SMALLINT,
    category_slug TEXT,
    media_id UUID,
    media_slug TEXT,
    media_type TEXT,
    media_is_favorite BOOLEAN,
    file_id UUID,
    file_path TEXT,
    file_type TEXT,
    file_scale TEXT
)
AS $$
BEGIN
    RETURN QUERY
    SELECT
        um.category_id,
        c.year AS category_year,
        c.slug AS category_slug,
        md.media_id,
        um.media_slug,
        md.media_type,
        CASE WHEN f.media_id
            IS NOT NULL THEN true
            ELSE false
            END AS media_is_favorite,
        md.file_id,
        md.file_path,
        md.file_type,
        md.file_scale
    FROM media.media m
    INNER JOIN media.user_media um
        ON um.media_id = m.id
    INNER JOIN media.category c
        ON c.id = um.category_id
    INNER JOIN media.media_detail md
        ON md.media_id = m.id
        AND (
            _exclude_src_files = FALSE
            OR
            md.file_scale <> 'src'
        )
    LEFT OUTER JOIN media.favorite f
        ON um.media_id = f.media_id
        AND f.created_by = _user_id
    WHERE
        um.media_id = _media_id
        AND
        um.user_id = _user_id;

    -- one that is waiting for a category, or was declined, for whoever may see it.  as if it
    -- were in the category it was last added to
    IF NOT FOUND THEN
        RETURN QUERY
        SELECT
            c.id,
            c.year,
            c.slug,
            md.media_id,
            media.build_media_slug(md.media_id),
            md.media_type,
            FALSE,
            md.file_id,
            md.file_path,
            md.file_type,
            md.file_scale
        FROM
        (
            SELECT s.category_id
            FROM media.category_submission s
            INNER JOIN media.media m
                ON m.id = s.media_id
            WHERE s.media_id = _media_id
                AND media.can_see_unpublished_media(_user_id, _media_id)
                -- in step with media.get_submissions: not in a category that is no business of
                -- theirs, if it was added to several
                AND
                (
                    s.submitted_by = _user_id
                    OR m.owner_id = _user_id
                    OR media.can_approve_media(_user_id, s.category_id)
                )
            ORDER BY
                s.created DESC,
                s.category_id
            LIMIT 1
        ) latest
        INNER JOIN media.category c
            ON c.id = latest.category_id
        INNER JOIN media.media_detail md
            ON md.media_id = _media_id
            AND (NOT _exclude_src_files OR md.file_scale <> 'src');
    END IF;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_media
    TO maw_media;
