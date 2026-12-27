-- gives a sign-in that is waiting to somebody who already has a user, for when they started
-- signing in another way.
--
-- whoever it is becomes that user, so this is how an account would be taken over: the caller
-- has to have checked, by some other means, that it is them.  a matching email is not that -
-- see media.create_external_identity.  media.can_manage_user keeps it from being used to
-- become an admin.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.attach_sign_in
(
    _user_id UUID,
    _external_id TEXT,
    _target_user_id UUID
)
RETURNS INTEGER
AS $$
DECLARE
    _sign_in media.external_identity%ROWTYPE;
BEGIN
    IF NOT media.has_permission(_user_id, 'user:manage') THEN
        RAISE NOTICE 'user % may not manage users', _user_id;
        RETURN 1;
    END IF;

    -- locked, as by every function that changes somebody's sign-ins
    PERFORM 1 FROM media.user u WHERE u.id = _target_user_id FOR UPDATE;

    IF NOT FOUND THEN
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

    -- being let in is something else than getting another way in
    IF EXISTS (SELECT 1 FROM media.user u WHERE u.id = _target_user_id AND u.disabled_at IS NOT NULL) THEN
        RAISE NOTICE 'user % is disabled', _target_user_id;
        RETURN 12;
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

    UPDATE media.external_identity ei
    SET user_id = _target_user_id,
        unconfirmed = EXISTS (SELECT 1 FROM media.external_identity other WHERE other.user_id = _target_user_id),
        rejected_at = NULL,
        rejected_by = NULL,
        modified = NOW()
    WHERE ei.external_id = _external_id;

    -- it may have been good for a week, when nobody had signed in as them yet
    UPDATE media.sign_in_token t
    SET expires = NOW()
    WHERE t.user_id = _target_user_id
        AND t.kind = 'link'
        AND t.used_at IS NULL
        AND t.expires > NOW();

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES
    (
        _user_id,
        'user.attach_sign_in',
        'user',
        _target_user_id,
        JSONB_BUILD_OBJECT('externalId', _external_id, 'email', _sign_in.email)
    );

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.attach_sign_in
    TO maw_media;
