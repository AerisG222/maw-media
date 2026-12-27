CREATE OR REPLACE FUNCTION media.create_external_identity
(
    _external_id TEXT,
    _name TEXT,
    _email TEXT,
    _email_verified BOOLEAN,
    _given_name TEXT,
    _surname TEXT,
    _picture TEXT
)
RETURNS TABLE
(
    external_id TEXT,
    external_profile_last_updated TIMESTAMPTZ,
    user_id UUID,
    user_last_updated TIMESTAMPTZ,
    is_admin BOOLEAN
)
AS $$
DECLARE
    _user_id UUID;
BEGIN
    IF NOT EXISTS (
        SELECT 1
        FROM media.external_identity ei
        WHERE ei.external_id = _external_id
    ) THEN
        INSERT INTO media.external_identity
        (
            external_id,
            created,
            modified,
            name,
            email,
            email_verified,
            given_name,
            surname,
            picture
        )
        VALUES
        (
            _external_id,
            NOW(),
            NOW(),
            _name,
            _email,
            _email_verified,
            _given_name,
            _surname,
            _picture
        );

        -- 2026-12-27 - an email only finds a user nobody has signed in as yet.
        --
        -- it used to find any user with the address, so an unknown sign-in was
        -- attached to somebody who already had one - and became them, admin and
        -- all.  a verified email says who controls the address today, not that they
        -- are who controlled it before: a domain lapses, or another provider vouches
        -- for the same address.  what identifies a person is the external id, which
        -- is matched above and is never reused.
        --
        -- what is left is the first sign-in of somebody set up ahead of time.  anyone
        -- else is left pending, including a person who starts using a second way of
        -- signing in: an admin has to attach that one, having checked it is them.
        -- see docs/content-management.md, section 3.10
        IF _email_verified THEN
            -- locked, and the check below made in a statement of its own, so that of two
            -- sign-ins arriving together the second waits and then sees what the first
            -- one did.  at most one row: uq_media_user$email
            SELECT u.id INTO _user_id
                FROM media.user u
                WHERE LOWER(u.email) = LOWER(_email)
                FOR UPDATE;

            IF EXISTS (
                SELECT 1
                FROM media.external_identity ei
                WHERE ei.user_id = _user_id
            ) THEN
                RAISE NOTICE 'not matching external identity % by email - user % already has a sign-in', _external_id, _user_id;
                _user_id := NULL;
            END IF;
        END IF;

        IF _user_id IS NOT NULL
        THEN
            UPDATE media.external_identity ei
                SET user_id = _user_id
                WHERE ei.external_id = _external_id;

            UPDATE media.user u
                SET
                    name = COALESCE(name, _name),
                    given_name = COALESCE(given_name, _given_name),
                    surname = COALESCE(surname, _surname),
                    picture_url = COALESCE(picture_url, _picture),
                    modified = NOW()
                WHERE u.id = _user_id;

            INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
            VALUES
            (
                _user_id,
                'user.match_sign_in',
                'user',
                _user_id,
                JSONB_BUILD_OBJECT('externalId', _external_id, 'email', _email)
            );
        END IF;
    END IF;

    RETURN QUERY
        SELECT *
        FROM media.get_user_state(_external_id);
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
   ON FUNCTION media.create_external_identity
   TO maw_media;
