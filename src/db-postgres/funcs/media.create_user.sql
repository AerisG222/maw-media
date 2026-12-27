-- makes a user for somebody who has not signed in yet, with the site groups and roles given.
-- nothing lets them in until they have been sent a link: media.create_sign_in_link.
--
-- _new_user_id is the caller's to make, as other ids are.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.create_user
(
    _user_id UUID,
    _new_user_id UUID,
    _name TEXT,
    _email TEXT,
    _group_ids UUID[],
    _role_ids UUID[]
)
RETURNS INTEGER
AS $$
DECLARE
    _status INTEGER;
BEGIN
    IF NOT media.has_permission(_user_id, 'user:manage') THEN
        RAISE NOTICE 'user % may not manage users', _user_id;
        RETURN 1;
    END IF;

    _group_ids := COALESCE(_group_ids, ARRAY[]::UUID[]);
    _role_ids := COALESCE(_role_ids, ARRAY[]::UUID[]);

    -- asked before making anything, as returning a status does not undo what was done
    _status := media.check_user_groups(NULL, _group_ids);

    IF _status = 0 THEN
        _status := media.check_user_roles(_user_id, NULL, _role_ids);
    END IF;

    IF _status <> 0 THEN
        RETURN _status;
    END IF;

    INSERT INTO media.user (id, created, modified, name, email)
    VALUES (_new_user_id, NOW(), NOW(), TRIM(_name), TRIM(_email))
    ON CONFLICT (LOWER(email)) DO NOTHING;

    IF NOT FOUND THEN
        RAISE NOTICE 'a user already has the email %', _email;
        RETURN 11;
    END IF;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES (_user_id, 'user.create', 'user', _new_user_id, JSONB_BUILD_OBJECT('email', TRIM(_email)));

    -- both were checked above, so one refusing now is a bug: fail, and undo all of it
    IF media.set_user_groups(_user_id, _new_user_id, _group_ids) <> 0
        OR media.set_user_roles(_user_id, _new_user_id, _role_ids) <> 0
    THEN
        RAISE EXCEPTION 'could not set the groups and roles of new user %', _new_user_id;
    END IF;

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.create_user
    TO maw_media;
