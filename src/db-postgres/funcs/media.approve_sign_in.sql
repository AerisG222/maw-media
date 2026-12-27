-- lets in somebody new: makes a user for a sign-in that is waiting, with the site groups
-- and roles given.  one that was rejected can still be let in.
--
-- _new_user_id is the caller's to make, as other ids are.
--
-- an address that already belongs to a user is refused.  it may be them with a second way of
-- signing in, which is for media.attach_sign_in, or it may not be them at all - and that is
-- for a person to find out, not for this to guess.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.approve_sign_in
(
    _user_id UUID,
    _external_id TEXT,
    _new_user_id UUID,
    _group_ids UUID[],
    _role_ids UUID[]
)
RETURNS INTEGER
AS $$
DECLARE
    _sign_in media.external_identity%ROWTYPE;
    _status INTEGER;
BEGIN
    IF NOT media.has_permission(_user_id, 'user:manage') THEN
        RAISE NOTICE 'user % may not manage users', _user_id;
        RETURN 1;
    END IF;

    -- locked, so two people deciding about the same one do not both succeed
    SELECT ei.*
    INTO _sign_in
    FROM media.external_identity ei
    WHERE ei.external_id = _external_id
        AND ei.user_id IS NULL
    FOR UPDATE;

    IF NOT FOUND THEN
        RAISE NOTICE 'no sign-in % is waiting', _external_id;
        RETURN 2;
    END IF;

    IF EXISTS (SELECT 1 FROM media.user u WHERE LOWER(u.email) = LOWER(_sign_in.email)) THEN
        RAISE NOTICE 'a user already has the email of sign-in %', _external_id;
        RETURN 11;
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

    INSERT INTO media.user (id, created, modified, name, email, email_verified, given_name, surname, picture_url)
    VALUES
    (
        _new_user_id,
        NOW(),
        NOW(),
        _sign_in.name,
        _sign_in.email,
        _sign_in.email_verified,
        _sign_in.given_name,
        _sign_in.surname,
        _sign_in.picture
    );

    UPDATE media.external_identity ei
    SET user_id = _new_user_id,
        rejected_at = NULL,
        rejected_by = NULL,
        modified = NOW()
    WHERE ei.external_id = _external_id;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES
    (
        _user_id,
        'user.approve',
        'user',
        _new_user_id,
        JSONB_BUILD_OBJECT('externalId', _external_id, 'email', _sign_in.email)
    );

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
    ON FUNCTION media.approve_sign_in
    TO maw_media;
