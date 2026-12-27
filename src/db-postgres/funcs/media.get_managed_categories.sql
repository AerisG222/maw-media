-- the categories somebody is working on, newest first: their own, and for an admin every
-- draft as well.
--
-- media.get_categories leaves out a category with no photos, as it has no tile to show.  so
-- this is the only place a new one can be found.
CREATE OR REPLACE FUNCTION media.get_managed_categories
(
    _user_id UUID
)
RETURNS TABLE
(
    id UUID,
    name TEXT,
    year SMALLINT,
    slug TEXT,
    effective_date DATE,
    modified TIMESTAMPTZ,
    owner_id UUID,
    owner_name TEXT,
    is_draft BOOLEAN,
    media_count BIGINT
)
AS $$
DECLARE
    _is_admin BOOLEAN = media.get_is_admin(_user_id);
BEGIN
    IF NOT EXISTS (SELECT 1 FROM media.user u WHERE u.id = _user_id AND u.disabled_at IS NULL) THEN
        RETURN;
    END IF;

    RETURN QUERY
    SELECT
        c.id,
        c.name,
        c.year,
        c.slug,
        c.effective_date,
        c.modified,
        c.owner_id,
        o.name,
        d.is_draft,
        (SELECT COUNT(1) FROM media.category_media cm WHERE cm.category_id = c.id)
    FROM media.category c
    CROSS JOIN LATERAL (SELECT media.get_is_draft(c.id) AS is_draft) d
    LEFT OUTER JOIN media.user o
        ON o.id = c.owner_id
    WHERE c.owner_id = _user_id
        OR (_is_admin AND d.is_draft)
    ORDER BY
        c.effective_date DESC,
        c.id;
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_managed_categories
    TO maw_media;
