-- somebody saying that a sign-in added to their user is theirs - see unconfirmed on
-- media.external_identity.  _external_id is the sign-in they say it with, which must be
-- another, and confirmed itself.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.confirm_sign_in
(
    _external_id TEXT,
    _target_external_id TEXT
)
RETURNS INTEGER
AS $$
DECLARE
    _user_id UUID;
    _unconfirmed BOOLEAN;
    _email TEXT;
BEGIN
    SELECT u.id, ei.unconfirmed
    INTO _user_id, _unconfirmed
    FROM media.external_identity ei
    INNER JOIN media.user u
        ON u.id = ei.user_id
    WHERE ei.external_id = _external_id
        AND u.disabled_at IS NULL
    FOR UPDATE OF u, ei;

    IF NOT FOUND THEN
        RAISE NOTICE 'sign-in % has not been let in', _external_id;
        RETURN 1;
    END IF;

    IF _unconfirmed THEN
        RAISE NOTICE 'sign-in % has not been confirmed', _external_id;
        RETURN 17;
    END IF;

    UPDATE media.external_identity ei
    SET unconfirmed = FALSE
    WHERE ei.external_id = _target_external_id
        AND ei.user_id = _user_id
        AND ei.unconfirmed
    RETURNING ei.email INTO _email;

    IF NOT FOUND THEN
        RAISE NOTICE 'user % has no sign-in % to confirm', _user_id, _target_external_id;
        RETURN 2;
    END IF;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES
    (
        _user_id,
        'user.confirm_sign_in',
        'user',
        _user_id,
        -- 'using' is the sign-in they said it with
        JSONB_BUILD_OBJECT('externalId', _target_external_id, 'email', _email, 'using', _external_id)
    );

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.confirm_sign_in
    TO maw_media;
