-- renames a role and replaces what it allows, for everybody who holds it.  admins only.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.update_role
(
    _user_id UUID,
    _role_id UUID,
    _name TEXT,
    _description TEXT,
    _permissions TEXT[]
)
RETURNS INTEGER
AS $$
DECLARE
    _is_system BOOLEAN;
    _before JSONB;
BEGIN
    IF NOT media.get_is_admin(_user_id) THEN
        RAISE NOTICE 'user % is not an admin', _user_id;
        RETURN 1;
    END IF;

    SELECT r.is_system
    INTO _is_system
    FROM media.role r
    WHERE r.id = _role_id
    FOR UPDATE;

    IF NOT FOUND THEN
        RAISE NOTICE 'there is no role %', _role_id;
        RETURN 2;
    END IF;

    IF _is_system THEN
        RAISE NOTICE 'role % is a system role and cannot be changed', _role_id;
        RETURN 4;
    END IF;

    IF EXISTS
    (
        SELECT 1
        FROM UNNEST(_permissions) AS requested(code)
        WHERE NOT EXISTS (SELECT 1 FROM media.permission p WHERE p.code = requested.code)
    )
    THEN
        RAISE NOTICE 'not all of these are permissions: %', _permissions;
        RETURN 7;
    END IF;

    IF EXISTS
    (
        SELECT 1
        FROM media.role x
        WHERE LOWER(TRIM(x.name)) = LOWER(TRIM(_name))
            AND x.id <> _role_id
    )
    THEN
        RAISE NOTICE 'there is already a role named %', _name;
        RETURN 9;
    END IF;

    _before := media.describe_role(_role_id);

    UPDATE media.role r
    SET name = TRIM(_name),
        description = TRIM(_description)
    WHERE r.id = _role_id;

    DELETE FROM media.role_permission rp
    WHERE rp.role_id = _role_id
        AND rp.permission_code <> ALL(COALESCE(_permissions, ARRAY[]::TEXT[]));

    INSERT INTO media.role_permission (role_id, permission_code, created, created_by)
    SELECT _role_id, p.code, NOW(), _user_id
    FROM media.permission p
    WHERE p.code = ANY(_permissions)
    ON CONFLICT DO NOTHING;

    IF _before = media.describe_role(_role_id) THEN
        RETURN 0;
    END IF;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES (_user_id, 'role.update', 'role', _role_id, JSONB_BUILD_OBJECT('from', _before, 'to', media.describe_role(_role_id)));

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.update_role
    TO maw_media;
