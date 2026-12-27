-- the groups somebody owns, and those they are in.
--
-- the counts are for the owner only, and null in any other group: members are told whose it
-- is, not who else is in it.  they say what adding somebody will show them, and why it cannot
-- be deleted - see media.delete_own_group.
--
-- site groups are listed only for somebody who may share, as they can ask to share with
-- them.  to anybody else their names are the admins' business.
CREATE OR REPLACE FUNCTION media.get_own_groups
(
    _user_id UUID
)
RETURNS TABLE
(
    id UUID,
    name TEXT,
    owner_id UUID,
    owner_name TEXT,
    member_count BIGINT,
    category_count BIGINT,
    restricted_media_count BIGINT
)
AS $$
DECLARE
    _can_share BOOLEAN = media.get_can_share(_user_id);
BEGIN
    IF NOT EXISTS (SELECT 1 FROM media.user u WHERE u.id = _user_id AND u.disabled_at IS NULL) THEN
        RETURN;
    END IF;

    RETURN QUERY
    SELECT
        g.id,
        g.name,
        g.owner_id,
        o.name,
        CASE WHEN g.owner_id = _user_id THEN (SELECT COUNT(1) FROM media.user_group ug WHERE ug.group_id = g.id) END,
        CASE WHEN g.owner_id = _user_id THEN (SELECT COUNT(1) FROM media.category_group cg WHERE cg.group_id = g.id) END,
        CASE WHEN g.owner_id = _user_id THEN (SELECT COUNT(1) FROM media.media_group mg WHERE mg.group_id = g.id) END
    FROM media.group g
    LEFT OUTER JOIN media.user o
        ON o.id = g.owner_id
    WHERE g.kind = 'normal'
        AND
        (
            g.owner_id = _user_id
            OR
            (
                (g.owner_id IS NOT NULL OR _can_share)
                AND EXISTS
                (
                    SELECT 1
                    FROM media.user_group ug
                    WHERE ug.group_id = g.id
                        AND ug.user_id = _user_id
                )
            )
        )
    ORDER BY
        LOWER(g.name),
        g.id;
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_own_groups
    TO maw_media;
