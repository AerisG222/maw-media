-- who is in a group that belongs to the caller.  the address is there so that they can spot
-- somebody they did not expect.
--
-- no rows for anybody else's group, or one of the site's.
CREATE OR REPLACE FUNCTION media.get_group_members
(
    _user_id UUID,
    _group_id UUID
)
RETURNS TABLE
(
    id UUID,
    name TEXT,
    email TEXT,
    email_verified BOOLEAN,
    added TIMESTAMPTZ
)
AS $$
BEGIN
    RETURN QUERY
    SELECT
        u.id,
        u.name,
        u.email,
        COALESCE(u.email_verified, FALSE),
        ug.created
    FROM media.group g
    INNER JOIN media.user o
        ON o.id = g.owner_id
        AND o.disabled_at IS NULL
    INNER JOIN media.user_group ug
        ON ug.group_id = g.id
    INNER JOIN media.user u
        ON u.id = ug.user_id
    WHERE g.id = _group_id
        AND g.owner_id = _user_id
        AND g.kind = 'normal'
    ORDER BY
        LOWER(u.name),
        u.id;
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_group_members
    TO maw_media;
