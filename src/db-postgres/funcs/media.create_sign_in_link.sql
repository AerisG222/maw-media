-- makes a link that adds a sign-in to a user: one set up ahead of time, or one who can no
-- longer sign in.
--
-- whoever opens it becomes that user, so the caller has to know it reaches the right person,
-- as for media.attach_sign_in.  it lasts an hour; or a week for a user nobody has ever signed
-- in as, who is waiting for it and has nothing of their own yet.  a new one ends the last.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.create_sign_in_link
(
    _user_id UUID,
    _target_user_id UUID,
    _id UUID,
    _token_hash BYTEA
)
RETURNS INTEGER
AS $$
DECLARE
    _disabled_at TIMESTAMPTZ;
    _is_new BOOLEAN;
BEGIN
    IF NOT media.has_permission(_user_id, 'user:manage') THEN
        RAISE NOTICE 'user % may not manage users', _user_id;
        RETURN 1;
    END IF;

    SELECT u.disabled_at
    INTO _disabled_at
    FROM media.user u
    WHERE u.id = _target_user_id
    FOR UPDATE;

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

    IF _disabled_at IS NOT NULL THEN
        RAISE NOTICE 'user % is disabled', _target_user_id;
        RETURN 12;
    END IF;

    UPDATE media.sign_in_token t
    SET expires = NOW()
    WHERE t.user_id = _target_user_id
        AND t.kind = 'link'
        AND t.used_at IS NULL
        AND t.expires > NOW();

    -- not just without a sign-in now: one whose last was removed has things to protect
    _is_new := NOT EXISTS (SELECT 1 FROM media.external_identity ei WHERE ei.user_id = _target_user_id)
        AND NOT EXISTS
        (
            SELECT 1
            FROM media.audit_event ae
            WHERE ae.subject_type = 'user'
                AND ae.subject_id = _target_user_id
                AND ae.action = 'user.remove_sign_in'
        );

    INSERT INTO media.sign_in_token (id, kind, token_hash, user_id, created, created_by, expires)
    VALUES
    (
        _id,
        'link',
        _token_hash,
        _target_user_id,
        NOW(),
        _user_id,
        NOW() + CASE WHEN _is_new THEN INTERVAL '7 days' ELSE INTERVAL '1 hour' END
    );

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES (_user_id, 'user.create_sign_in_link', 'user', _target_user_id, '{}'::JSONB);

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.create_sign_in_link
    TO maw_media;
