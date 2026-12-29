-- the user somebody is signed in as, made now if they have none: how somebody new gets in with
-- no admin having to agree.  no role comes with it, and nothing to see.
--
-- refused for a sign-in an admin turned away, as whoever sent the link may not know that; for
-- somebody disabled; and for an address somebody here already has.  that may be them signing in
-- another way, who would otherwise end up with two users, or not be them at all.  a matching
-- email never makes them that user - see media.create_external_identity.
--
-- _action and _detail are for the audit, of somebody new.
--
-- called only by other functions, which have decided that they may come in:
-- media.accept_invitation and media.join_share_link.
--
-- result is a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.let_in
(
    _external_id TEXT,
    _new_user_id UUID,
    _action TEXT,
    _detail JSONB
)
RETURNS TABLE
(
    user_id UUID,
    result INTEGER
)
AS $$
DECLARE
    _sign_in media.external_identity%ROWTYPE;
BEGIN
    SELECT ei.*
    INTO _sign_in
    FROM media.external_identity ei
    WHERE ei.external_id = _external_id
    FOR UPDATE;

    IF NOT FOUND THEN
        RAISE NOTICE 'there is no sign-in %', _external_id;
        RETURN QUERY SELECT NULL::UUID, 2;
        RETURN;
    END IF;

    IF _sign_in.user_id IS NOT NULL THEN
        IF EXISTS (SELECT 1 FROM media.user u WHERE u.id = _sign_in.user_id AND u.disabled_at IS NOT NULL) THEN
            RAISE NOTICE 'user % is disabled', _sign_in.user_id;
            RETURN QUERY SELECT NULL::UUID, 12;
            RETURN;
        END IF;

        RETURN QUERY SELECT _sign_in.user_id, 0;
        RETURN;
    END IF;

    IF _sign_in.rejected_at IS NOT NULL THEN
        RAISE NOTICE 'sign-in % was turned away', _external_id;
        RETURN QUERY SELECT NULL::UUID, 15;
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM media.user u WHERE LOWER(u.email) = LOWER(_sign_in.email)) THEN
        RAISE NOTICE 'a user already has the email of sign-in %', _external_id;
        RETURN QUERY SELECT NULL::UUID, 11;
        RETURN;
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
        modified = NOW()
    WHERE ei.external_id = _external_id;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES
    (
        _new_user_id,
        _action,
        'user',
        _new_user_id,
        JSONB_BUILD_OBJECT('externalId', _external_id, 'email', _sign_in.email) || _detail
    );

    RETURN QUERY SELECT _new_user_id, 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.let_in
    TO maw_media;
