-- lets in whoever is signed in with _external_id: makes them a user, and puts them in the
-- group the invitation is for.  somebody who has a user already just joins the group.
--
-- it takes the sign-in rather than a user, as they have none yet.  no role comes with it.
--
-- refused for a sign-in an admin turned away, as whoever sent this may not know that, and for
-- an address somebody here already has: it may be them signing in another way, who would
-- otherwise end up with two users, or not be them at all.  a matching email never makes them
-- that user - see media.create_external_identity.
--
-- _new_user_id is the caller's to make, as other ids are.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.accept_invitation
(
    _external_id TEXT,
    _token_hash BYTEA,
    _new_user_id UUID
)
RETURNS INTEGER
AS $$
DECLARE
    _invitation RECORD;
    _sign_in media.external_identity%ROWTYPE;
    _member_id UUID;
BEGIN
    -- the group and then the invitation, in the order deleting a group takes them.  only then
    -- is it asked whether it can be used: of two arriving together, the second sees what the
    -- first did
    PERFORM 1
    FROM media.group g
    WHERE g.id = (SELECT i.group_id FROM media.invitation i WHERE i.token_hash = _token_hash)
    FOR KEY SHARE;

    PERFORM 1
    FROM media.invitation i
    WHERE i.token_hash = _token_hash
    FOR UPDATE;

    SELECT i.*
    INTO _invitation
    FROM media.get_open_invitation(_token_hash) i;

    IF NOT FOUND THEN
        RAISE NOTICE 'the invitation is unknown, used, or too old';
        RETURN 14;
    END IF;

    SELECT ei.*
    INTO _sign_in
    FROM media.external_identity ei
    WHERE ei.external_id = _external_id
    FOR UPDATE;

    IF NOT FOUND THEN
        RAISE NOTICE 'there is no sign-in %', _external_id;
        RETURN 2;
    END IF;

    IF _invitation.created_by = _sign_in.user_id THEN
        RAISE NOTICE 'user % made this invitation themselves', _sign_in.user_id;
        RETURN 3;
    END IF;

    IF _sign_in.user_id IS NULL AND _sign_in.rejected_at IS NOT NULL THEN
        RAISE NOTICE 'sign-in % was turned away', _external_id;
        RETURN 15;
    END IF;

    IF EXISTS (SELECT 1 FROM media.user u WHERE u.id = _sign_in.user_id AND u.disabled_at IS NOT NULL) THEN
        RAISE NOTICE 'user % is disabled', _sign_in.user_id;
        RETURN 12;
    END IF;

    IF _invitation.email IS NOT NULL
        AND NOT (COALESCE(_sign_in.email_verified, FALSE) AND LOWER(_sign_in.email) = LOWER(_invitation.email))
    THEN
        RAISE NOTICE 'the invitation is for another address than that of sign-in %', _external_id;
        RETURN 18;
    END IF;

    _member_id := _sign_in.user_id;

    IF _member_id IS NULL THEN
        IF EXISTS (SELECT 1 FROM media.user u WHERE LOWER(u.email) = LOWER(_sign_in.email)) THEN
            RAISE NOTICE 'a user already has the email of sign-in %', _external_id;
            RETURN 11;
        END IF;

        _member_id := _new_user_id;

        INSERT INTO media.user (id, created, modified, name, email, email_verified, given_name, surname, picture_url)
        VALUES
        (
            _member_id,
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
        SET user_id = _member_id,
            modified = NOW()
        WHERE ei.external_id = _external_id;

        INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
        VALUES
        (
            _member_id,
            'user.accept_invitation',
            'user',
            _member_id,
            JSONB_BUILD_OBJECT
            (
                'externalId', _external_id,
                'email', _sign_in.email,
                'invitationId', _invitation.id,
                'invitedBy', _invitation.created_by_name
            )
        );
    END IF;

    UPDATE media.invitation i
    SET accepted_at = NOW(),
        accepted_by = _member_id
    WHERE i.id = _invitation.id;

    IF _invitation.group_id IS NOT NULL THEN
        INSERT INTO media.user_group (user_id, group_id, created, created_by)
        VALUES (_member_id, _invitation.group_id, NOW(), _invitation.created_by)
        ON CONFLICT (user_id, group_id) DO NOTHING;

        IF FOUND THEN
            INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
            SELECT
                _member_id,
                'group.accept_invitation',
                'group',
                _invitation.group_id,
                JSONB_BUILD_OBJECT('userId', u.id, 'name', u.name, 'invitationId', _invitation.id, 'invitedBy', _invitation.created_by_name)
            FROM media.user u
            WHERE u.id = _member_id;

            PERFORM media.mark_access_changed(ARRAY[_member_id]);
        END IF;
    END IF;

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.accept_invitation
    TO maw_media;
