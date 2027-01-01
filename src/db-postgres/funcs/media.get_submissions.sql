-- photos that were added to a category and are not in it, waiting or declined: those the caller
-- decides about, and those they added or that are theirs.  one row per file.
--
-- nobody else is told that anything is waiting, not even how much.
--
-- upload_id and file_name are the original, where there is one and the caller may have it: see
-- media.get_uploads.
-- 2026-12-31 - add upload_id and file_name to return
DROP FUNCTION IF EXISTS media.get_submissions(UUID, UUID, BOOLEAN);

CREATE OR REPLACE FUNCTION media.get_submissions
(
    _user_id UUID,
    _category_id UUID = NULL,
    _exclude_src_files BOOLEAN = FALSE
)
RETURNS TABLE
(
    category_id UUID,
    category_name TEXT,
    category_year SMALLINT,
    category_slug TEXT,
    category_owner_id UUID,
    media_id UUID,
    media_slug TEXT,
    media_type TEXT,
    file_id UUID,
    file_path TEXT,
    file_type TEXT,
    file_scale TEXT,
    submitted_by UUID,
    submitted_by_name TEXT,
    created TIMESTAMPTZ,
    declined_at TIMESTAMPTZ,
    reason TEXT,
    can_decide BOOLEAN,
    is_yours BOOLEAN,
    upload_id UUID,
    file_name TEXT
)
AS $$
DECLARE
    _is_admin BOOLEAN = media.get_is_admin(_user_id);
BEGIN
    IF NOT EXISTS (SELECT 1 FROM media.user u WHERE u.id = _user_id AND u.disabled_at IS NULL) THEN
        RETURN;
    END IF;

    RETURN QUERY
    WITH decides AS MATERIALIZED
    (
        -- once for each category, not for each photo
        SELECT
            x.category_id,
            media.can_approve_media(_user_id, x.category_id) AS can_decide
        FROM
        (
            SELECT DISTINCT s.category_id
            FROM media.category_submission s
            WHERE _category_id IS NULL
                OR s.category_id = _category_id
        ) x
    ),
    photos AS MATERIALIZED
    (
        -- likewise, before there is a row for each file: working out a name is a query
        SELECT
            s.category_id,
            s.media_id,
            s.submitted_by,
            s.created,
            s.declined_at,
            s.reason,
            d.can_decide,
            COALESCE(s.submitted_by = _user_id OR m.owner_id = _user_id, FALSE) AS is_yours,
            m.created AS taken,
            media.build_media_slug(m.id) AS slug
        FROM media.category_submission s
        INNER JOIN decides d
            ON d.category_id = s.category_id
        INNER JOIN media.media m
            ON m.id = s.media_id
        WHERE d.can_decide
            OR s.submitted_by = _user_id
            OR m.owner_id = _user_id
    )
    SELECT
        c.id,
        c.name,
        c.year,
        c.slug,
        c.owner_id,
        p.media_id,
        p.slug,
        md.media_type,
        md.file_id,
        md.file_path,
        md.file_type,
        md.file_scale,
        u.id,
        u.name,
        p.created,
        p.declined_at,
        p.reason,
        p.can_decide,
        p.is_yours,
        up.id,
        up.file_name
    FROM photos p
    INNER JOIN media.category c
        ON c.id = p.category_id
    INNER JOIN media.user u
        ON u.id = p.submitted_by
    INNER JOIN media.media_detail md
        ON md.media_id = p.media_id
        AND (NOT _exclude_src_files OR md.file_scale <> 'src')
    LEFT OUTER JOIN media.upload up
        ON up.media_id = p.media_id
        AND up.status = 'received'
        AND (up.user_id = _user_id OR _is_admin OR (p.can_decide AND p.declined_at IS NULL))
    ORDER BY
        c.effective_date DESC,
        c.id,
        LOWER(u.name),
        u.id,
        p.taken,
        p.media_id;
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_submissions
    TO maw_media;
