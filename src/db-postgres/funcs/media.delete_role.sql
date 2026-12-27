-- deletes a role, once nobody holds it.  admins only.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.delete_role
(
    _user_id UUID,
    _role_id UUID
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

    IF EXISTS (SELECT 1 FROM media.user_role ur WHERE ur.role_id = _role_id) THEN
        RAISE NOTICE 'somebody still holds role %', _role_id;
        RETURN 10;
    END IF;

    _before := media.describe_role(_role_id);

    DELETE FROM media.role r
    WHERE r.id = _role_id;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES (_user_id, 'role.delete', 'role', _role_id, _before);

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.delete_role
    TO maw_media;
