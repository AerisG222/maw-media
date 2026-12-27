-- every role and what it allows.  no rows for a caller who may not manage users.
--
-- the admin role is listed with every permission, though it has no rows saying so.
CREATE OR REPLACE FUNCTION media.get_roles
(
    _user_id UUID
)
RETURNS TABLE
(
    id UUID,
    name TEXT,
    description TEXT,
    is_system BOOLEAN,
    permissions TEXT[]
)
AS $$
BEGIN
    IF NOT media.has_permission(_user_id, 'user:manage') THEN
        RETURN;
    END IF;

    RETURN QUERY
    SELECT
        r.id,
        r.name,
        r.description,
        r.is_system,
        ARRAY
        (
            SELECT p.code
            FROM media.permission p
            WHERE r.is_system
                OR EXISTS
                (
                    SELECT 1
                    FROM media.role_permission rp
                    WHERE rp.role_id = r.id
                        AND rp.permission_code = p.code
                )
            ORDER BY p.sort_order
        )
    FROM media.role r
    ORDER BY
        r.is_system DESC,
        LOWER(r.name);
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_roles
    TO maw_media;
