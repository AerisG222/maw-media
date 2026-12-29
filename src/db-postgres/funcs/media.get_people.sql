-- who somebody may add to a group of theirs, or share a category with:
--
--   people in a site group with them
--   people in a group of theirs, and whoever owns a group they are in
--   people who accepted an invitation from them, which may have been without a group
--   people who joined by a view only link to a category of theirs: media.join_share_link
--
-- and for an admin, everybody.  two people in somebody else's group are not shown each other:
-- its members are for its owner to know.  so nobody can browse everyone there is.
--
-- group_ids are the caller's own groups that each is in.
--
-- no rows for a caller who may not share, nor anybody disabled.
CREATE OR REPLACE FUNCTION media.get_people
(
    _user_id UUID
)
RETURNS TABLE
(
    id UUID,
    name TEXT,
    group_ids UUID[]
)
AS $$
DECLARE
    _is_admin BOOLEAN = media.get_is_admin(_user_id);
BEGIN
    IF NOT media.get_can_share(_user_id) THEN
        RETURN;
    END IF;

    RETURN QUERY
    WITH known AS
    (
        SELECT theirs.user_id
        FROM media.user_group mine
        INNER JOIN media.group g
            ON g.id = mine.group_id
        INNER JOIN media.user_group theirs
            ON theirs.group_id = g.id
        WHERE mine.user_id = _user_id
            AND g.owner_id IS NULL

        UNION

        SELECT ug.user_id
        FROM media.user_group ug
        INNER JOIN media.group g
            ON g.id = ug.group_id
        WHERE g.owner_id = _user_id

        UNION

        SELECT g.owner_id
        FROM media.user_group ug
        INNER JOIN media.group g
            ON g.id = ug.group_id
        WHERE ug.user_id = _user_id
            AND g.owner_id IS NOT NULL

        UNION

        SELECT i.accepted_by
        FROM media.invitation i
        WHERE i.created_by = _user_id
            AND i.accepted_by IS NOT NULL

        UNION

        SELECT j.user_id
        FROM media.share_link_join j
        INNER JOIN media.share_link sl
            ON sl.id = j.link_id
        INNER JOIN media.category c
            ON c.id = sl.category_id
        WHERE c.owner_id = _user_id
    )
    SELECT
        u.id,
        u.name,
        ARRAY
        (
            SELECT ug.group_id
            FROM media.user_group ug
            INNER JOIN media.group g
                ON g.id = ug.group_id
            WHERE ug.user_id = u.id
                AND g.owner_id = _user_id
                AND g.kind = 'normal'
            ORDER BY ug.group_id
        )
    FROM media.user u
    WHERE u.id <> _user_id
        AND u.disabled_at IS NULL
        AND (_is_admin OR u.id IN (SELECT k.user_id FROM known k))
    ORDER BY
        LOWER(u.name),
        u.id;
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_people
    TO maw_media;
