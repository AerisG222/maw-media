-- the groups a category is granted to, for an admin screen to show the current
-- choice.
--
--   result 0  ok - group_ids holds the groups, in name order
--   result 1  the caller is not an admin
--   result 2  no such category
--
-- read from media.category_group directly rather than through the caller's own
-- visibility, the way media.get_media_groups is, so an admin can always see what a
-- category is granted.
CREATE OR REPLACE FUNCTION media.get_category_groups
(
    _user_id UUID,
    _category_id UUID,
    OUT result INTEGER,
    OUT group_ids UUID[]
)
AS $$
BEGIN
    IF NOT (SELECT * FROM media.get_is_admin(_user_id)) THEN
        result := 1;
        RETURN;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM media.category WHERE id = _category_id) THEN
        result := 2;
        RETURN;
    END IF;

    SELECT COALESCE(ARRAY_AGG(g.id ORDER BY g.name, g.id), ARRAY[]::UUID[])
    INTO group_ids
    FROM media.category_group cg
    INNER JOIN media.group g
        ON g.id = cg.group_id
    WHERE cg.category_id = _category_id;

    result := 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_category_groups
    TO maw_media;
