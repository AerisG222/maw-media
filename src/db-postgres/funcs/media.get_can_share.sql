-- whether somebody may make groups, and decide who is in them: whoever owns a category, or
-- could make one.  not a permission, because owning something is what brings it
-- (docs/content-management.md, section 3.1).
CREATE OR REPLACE FUNCTION media.get_can_share
(
    _user_id UUID
)
RETURNS BOOLEAN
AS $$
BEGIN
    RETURN media.has_permission(_user_id, 'category:create')
        OR EXISTS
        (
            SELECT 1
            FROM media.category c
            INNER JOIN media.user u
                ON u.id = c.owner_id
            WHERE c.owner_id = _user_id
                AND u.disabled_at IS NULL
        );
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_can_share
    TO maw_media;
