-- the site's own groups, for managing users.  no rows for a caller who may not.
--
-- the counts say why one cannot be deleted - see media.delete_group.  is_admin marks the one
-- everything is shown to, which goes with the admin role.
--
-- not media.get_groups, which is for choosing who may see a photo: that has the groups
-- people own too, and is for admins only.
CREATE OR REPLACE FUNCTION media.get_site_groups
(
    _user_id UUID
)
RETURNS TABLE
(
    id UUID,
    name TEXT,
    is_admin BOOLEAN,
    category_count BIGINT,
    restricted_media_count BIGINT
)
AS $$
BEGIN
    IF NOT media.has_permission(_user_id, 'user:manage') THEN
        RETURN;
    END IF;

    RETURN QUERY
    SELECT
        g.id,
        g.name,
        g.id IS NOT DISTINCT FROM media.get_admin_group_id(),
        (SELECT COUNT(1) FROM media.category_group cg WHERE cg.group_id = g.id),
        (SELECT COUNT(1) FROM media.media_group mg WHERE mg.group_id = g.id)
    FROM media.group g
    WHERE g.owner_id IS NULL
    ORDER BY
        LOWER(g.name),
        g.id;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_site_groups
    TO maw_media;
