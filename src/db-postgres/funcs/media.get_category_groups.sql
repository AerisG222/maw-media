-- the groups a category is granted to, for a screen to show the current
-- choice.
--
--   result 0  ok - group_ids holds the groups, in name order.  a personal group is not among
--             them: nobody chooses it, and media.set_category_groups leaves it alone
--   result 1  the caller does not have category:share
--   result 2  no such category, or none the caller can see
--
-- an admin can see this of any category, including one hidden from them.
-- see media.can_change_category
CREATE OR REPLACE FUNCTION media.get_category_groups
(
    _user_id UUID,
    _category_id UUID,
    OUT result INTEGER,
    OUT group_ids UUID[]
)
AS $$
BEGIN
    IF NOT media.has_permission(_user_id, 'category:share') THEN
        result := 1;
        RETURN;
    END IF;

    IF NOT media.can_change_category(_user_id, _category_id, 'category:share') THEN
        result := 2;
        RETURN;
    END IF;

    SELECT COALESCE(ARRAY_AGG(g.id ORDER BY g.name, g.id), ARRAY[]::UUID[])
    INTO group_ids
    FROM media.category_group cg
    INNER JOIN media.group g
        ON g.id = cg.group_id
    WHERE cg.category_id = _category_id
        AND g.kind = 'normal';

    result := 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_category_groups
    TO maw_media;
