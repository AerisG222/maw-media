-- whether a user may do everything.
--
-- 2026-12-27 - the admin *role* decides.  it was membership of the group named admin,
-- which now only decides what somebody sees: seed/media.role.sql gave the role to
-- everybody who was in it.  a disabled user is not an admin, whatever they hold.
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
        FROM media.user_role ur
        INNER JOIN media.role r
            ON r.id = ur.role_id
        INNER JOIN media.user u
            ON u.id = ur.user_id
        WHERE
            ur.user_id = _user_id
            AND
            r.name = 'admin'
            AND
            u.disabled_at IS NULL;

    RETURN _is_admin;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_is_admin
    TO maw_media;
