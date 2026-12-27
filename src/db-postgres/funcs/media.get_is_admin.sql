-- admins are the members of the site group named admin, until the permissions in
-- docs/content-management.md replace this
CREATE OR REPLACE FUNCTION media.get_is_admin
(
    _user_id UUID
)
RETURNS BOOLEAN
AS $$
DECLARE
    _is_admin BOOLEAN = FALSE;
BEGIN
    SELECT COUNT(1) > 0 INTO _is_admin
        FROM media.user_group ug
        INNER JOIN media.group g
            ON g.id = ug.group_id
        WHERE
            ug.user_id = _user_id
            AND
            g.name = 'admin'
            AND
            -- the site's group, and not one somebody made and called admin
            g.owner_id IS NULL;

    RETURN _is_admin;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_is_admin
    TO maw_media;
