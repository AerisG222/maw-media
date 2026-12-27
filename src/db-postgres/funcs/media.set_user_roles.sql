-- sets the roles a user holds, replacing the ones they hold now.
--
-- the admin role brings the admin group with it, and takes it away again: one is doing
-- everything and the other seeing everything, and an admin with only half would be a
-- mystery to whoever had to work out why.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.set_user_roles
(
    _user_id UUID,
    _target_user_id UUID,
    _role_ids UUID[]
)
RETURNS INTEGER
AS $$
DECLARE
    _status INTEGER;
    _before UUID[];
    _admin_role_id UUID;
    _admin_group_id UUID;
BEGIN
    -- one change to who is an admin at a time.  otherwise two admins, each demoting or
    -- disabling the other, would both succeed and leave none
    PERFORM 1 FROM media.role r WHERE r.is_system FOR UPDATE;

    IF NOT media.has_permission(_user_id, 'user:manage') THEN
        RAISE NOTICE 'user % may not manage users', _user_id;
        RETURN 1;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM media.user u WHERE u.id = _target_user_id) THEN
        RAISE NOTICE 'there is no user %', _target_user_id;
        RETURN 2;
    END IF;

    IF _user_id = _target_user_id THEN
        RAISE NOTICE 'user % may not change their own access', _user_id;
        RETURN 3;
    END IF;

    IF NOT media.can_manage_user(_user_id, _target_user_id) THEN
        RAISE NOTICE 'user % may not manage user %', _user_id, _target_user_id;
        RETURN 4;
    END IF;

    _role_ids := COALESCE(_role_ids, ARRAY[]::UUID[]);
    _status := media.check_user_roles(_user_id, _target_user_id, _role_ids);

    IF _status <> 0 THEN
        RETURN _status;
    END IF;

    SELECT COALESCE(ARRAY_AGG(ur.role_id), ARRAY[]::UUID[])
    INTO _before
    FROM media.user_role ur
    WHERE ur.user_id = _target_user_id;

    IF _before @> _role_ids AND _before <@ _role_ids THEN
        RETURN 0;
    END IF;

    DELETE FROM media.user_role ur
    WHERE ur.user_id = _target_user_id
        AND ur.role_id <> ALL(_role_ids);

    INSERT INTO media.user_role (user_id, role_id, created, created_by)
    SELECT _target_user_id, r.id, NOW(), _user_id
    FROM media.role r
    WHERE r.id = ANY(_role_ids)
        AND r.id <> ALL(_before);

    SELECT r.id INTO _admin_role_id FROM media.role r WHERE r.is_system;
    _admin_group_id := media.get_admin_group_id();

    IF _admin_group_id IS NOT NULL THEN
        IF _admin_role_id = ANY(_role_ids) THEN
            INSERT INTO media.user_group (user_id, group_id, created, created_by)
            VALUES (_target_user_id, _admin_group_id, NOW(), _user_id)
            ON CONFLICT DO NOTHING;

            IF FOUND THEN
                PERFORM media.mark_access_changed(ARRAY[_target_user_id]);
            END IF;
        ELSIF _admin_role_id = ANY(_before) THEN
            DELETE FROM media.user_group ug
            WHERE ug.user_id = _target_user_id
                AND ug.group_id = _admin_group_id;

            IF FOUND THEN
                PERFORM media.mark_access_changed(ARRAY[_target_user_id]);
            END IF;
        END IF;
    END IF;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES
    (
        _user_id,
        'user.set_roles',
        'user',
        _target_user_id,
        JSONB_BUILD_OBJECT('from', media.describe_roles(_before), 'to', media.describe_roles(_role_ids))
    );

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.set_user_roles
    TO maw_media;
