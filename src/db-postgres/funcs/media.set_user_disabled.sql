-- shuts a user out, or lets them back in.  everything they made, and every group and role
-- they have, stays as it is: see media.user.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.set_user_disabled
(
    _user_id UUID,
    _target_user_id UUID,
    _disabled BOOLEAN
)
RETURNS INTEGER
AS $$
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

    UPDATE media.user u
    SET disabled_at = CASE WHEN _disabled THEN NOW() END,
        disabled_by = CASE WHEN _disabled THEN _user_id END,
        modified = NOW()
    WHERE u.id = _target_user_id
        AND (u.disabled_at IS NOT NULL) <> _disabled;

    IF FOUND THEN
        INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
        VALUES
        (
            _user_id,
            CASE WHEN _disabled THEN 'user.disable' ELSE 'user.enable' END,
            'user',
            _target_user_id,
            '{}'::JSONB
        );
    END IF;

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.set_user_disabled
    TO maw_media;
