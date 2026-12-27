-- turns away a sign-in that is waiting, so it stops being listed as such.  it can still be
-- let in later.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.reject_sign_in
(
    _user_id UUID,
    _external_id TEXT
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

    IF _sign_in.rejected_at IS NOT NULL THEN
        RETURN 0;
    END IF;

    UPDATE media.external_identity ei
    SET rejected_at = NOW(),
        rejected_by = _user_id
    WHERE ei.external_id = _external_id;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES
    (
        _user_id,
        'sign_in.reject',
        'sign_in',
        NULL,
        JSONB_BUILD_OBJECT('externalId', _external_id, 'email', _sign_in.email)
    );

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.reject_sign_in
    TO maw_media;
