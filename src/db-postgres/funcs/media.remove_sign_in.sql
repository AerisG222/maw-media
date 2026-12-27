-- takes a sign-in away from a user.  only what media.remove_own_sign_in and
-- media.remove_user_sign_in have in common: they decide whether it may be done, and have
-- locked the user.
--
-- it is deleted, not left waiting, so whoever has it is a stranger again if they come back.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.remove_sign_in
(
    _user_id UUID,
    _target_user_id UUID,
    _external_id TEXT
)
RETURNS INTEGER
AS $$
DECLARE
    _email TEXT;
BEGIN
    DELETE FROM media.external_identity ei
    WHERE ei.external_id = _external_id
        AND ei.user_id = _target_user_id
    RETURNING ei.email INTO _email;

    IF NOT FOUND THEN
        RAISE NOTICE 'user % has no sign-in %', _target_user_id, _external_id;
        RETURN 2;
    END IF;

    -- it may have been taken away because it was not theirs, and have made one of these
    UPDATE media.sign_in_token t
    SET expires = NOW()
    WHERE t.user_id = _target_user_id
        AND t.kind = 'code'
        AND t.used_at IS NULL
        AND t.expires > NOW();

    -- what is left has nobody to confirm it, and whoever could have chose to leave it
    UPDATE media.external_identity ei
    SET unconfirmed = FALSE
    WHERE ei.user_id = _target_user_id
        AND NOT EXISTS
        (
            SELECT 1
            FROM media.external_identity other
            WHERE other.user_id = _target_user_id
                AND NOT other.unconfirmed
        );

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES
    (
        _user_id,
        'user.remove_sign_in',
        'user',
        _target_user_id,
        JSONB_BUILD_OBJECT('externalId', _external_id, 'email', _email)
    );

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.remove_sign_in
    TO maw_media;
