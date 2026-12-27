-- makes a role, which nobody holds yet.  admins only.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.create_role
(
    _user_id UUID,
    _role_id UUID,
    _name TEXT,
    _description TEXT,
    _permissions TEXT[]
)
RETURNS INTEGER
AS $$
BEGIN
    IF NOT media.get_is_admin(_user_id) THEN
        RAISE NOTICE 'user % is not an admin', _user_id;
        RETURN 1;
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
    )
    THEN
        RAISE NOTICE 'there is already a role named %', _name;
        RETURN 9;
    END IF;

    INSERT INTO media.role (id, name, description, created, created_by)
    VALUES (_role_id, TRIM(_name), TRIM(_description), NOW(), _user_id);

    INSERT INTO media.role_permission (role_id, permission_code, created, created_by)
    SELECT _role_id, p.code, NOW(), _user_id
    FROM media.permission p
    WHERE p.code = ANY(_permissions);

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES (_user_id, 'role.create', 'role', _role_id, media.describe_role(_role_id));

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.create_role
    TO maw_media;
