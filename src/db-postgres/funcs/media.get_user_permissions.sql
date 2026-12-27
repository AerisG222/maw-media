-- every permission a user has, for the api to say what they may do.  empty for a user
-- who is disabled, or null.
--
-- the one definition of who may do what: media.has_permission asks this.  admins hold
-- all of them, including any added later, without rows that could be got wrong.
--
-- apart from media.get_user_state, rather than a column of it, because a schema deploy
-- goes out before the api: the running api needs exactly the columns that has, and
-- would refuse everybody if there were one more.
CREATE OR REPLACE FUNCTION media.get_user_permissions
(
    _user_id UUID
)
RETURNS TEXT[]
AS $$
BEGIN
    IF media.get_is_admin(_user_id) THEN
        RETURN (SELECT ARRAY_AGG(p.code ORDER BY p.sort_order) FROM media.permission p);
    END IF;

    RETURN COALESCE
    (
        (
            SELECT ARRAY_AGG(p.code ORDER BY p.sort_order)
            FROM media.permission p
            WHERE EXISTS
            (
                SELECT 1
                FROM media.role_permission rp
                INNER JOIN media.user_role ur
                    ON ur.role_id = rp.role_id
                INNER JOIN media.user u
                    ON u.id = ur.user_id
                WHERE rp.permission_code = p.code
                    AND ur.user_id = _user_id
                    AND u.disabled_at IS NULL
            )
        ),
        ARRAY[]::TEXT[]
    );
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_user_permissions
    TO maw_media;
