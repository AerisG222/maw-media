-- everybody who has been let in, disabled or not, for managing them.  no rows for a caller
-- who may not.
--
-- group_ids has the groups people own as well as the site's; media.set_user_groups only
-- changes the latter.  a personal group is left out, as it is nobody's to manage.  can_manage says whether the caller may change this one, so a screen
-- need not work the rules out again.
CREATE OR REPLACE FUNCTION media.get_users
(
    _user_id UUID
)
RETURNS TABLE
(
    id UUID,
    name TEXT,
    email TEXT,
    picture_url TEXT,
    created TIMESTAMPTZ,
    disabled_at TIMESTAMPTZ,
    is_primary_admin BOOLEAN,
    can_manage BOOLEAN,
    group_ids UUID[],
    role_ids UUID[]
)
AS $$
BEGIN
    IF NOT media.has_permission(_user_id, 'user:manage') THEN
        RETURN;
    END IF;

    RETURN QUERY
    SELECT
        u.id,
        u.name,
        u.email,
        u.picture_url,
        u.created,
        u.disabled_at,
        u.is_primary_admin,
        u.id <> _user_id AND media.can_manage_user(_user_id, u.id),
        ARRAY
        (
            SELECT ug.group_id
            FROM media.user_group ug
            INNER JOIN media.group g
                ON g.id = ug.group_id
            WHERE ug.user_id = u.id
                AND g.kind = 'normal'
            ORDER BY ug.group_id
        ),
        ARRAY(SELECT ur.role_id FROM media.user_role ur WHERE ur.user_id = u.id ORDER BY ur.role_id)
    FROM media.user u
    ORDER BY
        LOWER(u.name),
        u.id;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_users
    TO maw_media;
