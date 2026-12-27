-- the people one category is shared with by themselves rather than through a group, leaving
-- out its owner.  how: tables/media.group.sql, on personal groups.
--
-- no rows for a caller who may not change who sees it.
CREATE OR REPLACE FUNCTION media.get_category_people
(
    _user_id UUID,
    _category_id UUID
)
RETURNS TABLE
(
    id UUID,
    name TEXT
)
AS $$
BEGIN
    IF NOT media.can_change_category(_user_id, _category_id, 'category:share') THEN
        RETURN;
    END IF;

    RETURN QUERY
    SELECT
        u.id,
        u.name
    FROM media.category_group cg
    INNER JOIN media.category c
        ON c.id = cg.category_id
    INNER JOIN media.group g
        ON g.id = cg.group_id
        AND g.kind = 'personal'
        AND g.owner_id IS DISTINCT FROM c.owner_id
    INNER JOIN media.user u
        ON u.id = g.owner_id
    WHERE cg.category_id = _category_id
    ORDER BY
        LOWER(u.name),
        u.id;
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_category_people
    TO maw_media;
