-- what is waiting for an admin to decide, longest waiting first.  no rows for anybody else.
--
-- one that has been shared some other way since is no longer a question.
CREATE OR REPLACE FUNCTION media.get_share_requests
(
    _user_id UUID
)
RETURNS TABLE
(
    category_id UUID,
    category_name TEXT,
    category_year SMALLINT,
    category_slug TEXT,
    media_count BIGINT,
    group_id UUID,
    group_name TEXT,
    member_count BIGINT,
    requested_by UUID,
    requested_by_name TEXT,
    created TIMESTAMPTZ
)
AS $$
BEGIN
    IF NOT media.get_is_admin(_user_id) THEN
        RETURN;
    END IF;

    RETURN QUERY
    SELECT
        c.id,
        c.name,
        c.year,
        c.slug,
        (SELECT COUNT(1) FROM media.category_media cm WHERE cm.category_id = c.id),
        g.id,
        g.name,
        (SELECT COUNT(1) FROM media.user_group ug WHERE ug.group_id = g.id),
        u.id,
        u.name,
        sr.created
    FROM media.share_request sr
    INNER JOIN media.category c
        ON c.id = sr.category_id
    INNER JOIN media.group g
        ON g.id = sr.group_id
    INNER JOIN media.user u
        ON u.id = sr.requested_by
    WHERE sr.decided_at IS NULL
        AND NOT EXISTS
        (
            SELECT 1
            FROM media.category_group cg
            WHERE cg.category_id = sr.category_id
                AND cg.group_id = sr.group_id
        )
    ORDER BY
        sr.created,
        c.id,
        g.id;
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_share_requests
    TO maw_media;
