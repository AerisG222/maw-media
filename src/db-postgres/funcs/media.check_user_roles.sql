-- whether the caller may give a user these roles.  apart from media.set_user_roles for the
-- reason media.check_user_groups gives.
--
-- only roles the user does not have yet are judged: what they already hold is
-- media.can_manage_user's business.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.check_user_roles
(
    _user_id UUID,
    _target_user_id UUID,
    _role_ids UUID[]
)
RETURNS INTEGER
AS $$
BEGIN
    IF EXISTS
    (
        SELECT 1
        FROM UNNEST(_role_ids) AS requested(id)
        LEFT OUTER JOIN media.role r
            ON r.id = requested.id
        WHERE r.id IS NULL
    )
    THEN
        RAISE NOTICE 'not all of these are roles: %', _role_ids;
        RETURN 6;
    END IF;

    -- a system role has no permission rows to compare, as it holds all of them
    IF NOT media.get_is_admin(_user_id) AND EXISTS
    (
        SELECT 1
        FROM media.role r
        LEFT OUTER JOIN media.role_permission rp
            ON rp.role_id = r.id
        WHERE r.id = ANY(_role_ids)
            AND (r.is_system OR rp.permission_code <> ALL(media.get_user_permissions(_user_id)))
            AND NOT EXISTS
            (
                SELECT 1
                FROM media.user_role ur
                WHERE ur.user_id = _target_user_id
                    AND ur.role_id = r.id
            )
    )
    THEN
        RAISE NOTICE 'user % does not have everything these roles allow', _user_id;
        RETURN 8;
    END IF;

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.check_user_roles
    TO maw_media;
