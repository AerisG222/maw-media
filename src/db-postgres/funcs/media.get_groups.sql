-- every group, for an admin choosing who may see a category or a restricted media.
--
-- the one place a group's name is looked up: everything else that reads or sets groups
-- uses ids, because two people can each have a "friend".  owner_id tells those apart,
-- and is null for the site's own groups.
--
-- no rows for a caller who is not an admin.
CREATE OR REPLACE FUNCTION media.get_groups
(
    _user_id UUID
)
RETURNS TABLE
(
    id UUID,
    name TEXT,
    owner_id UUID
)
AS $$
BEGIN
    IF NOT (SELECT * FROM media.get_is_admin(_user_id)) THEN
        RETURN;
    END IF;

    RETURN QUERY
    SELECT
        g.id,
        g.name,
        g.owner_id
    FROM media.group g
    ORDER BY
        g.name,
        g.id;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_groups
    TO maw_media;
