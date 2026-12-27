-- adds the sign-in being used to the user a link or code is for, once.
--
-- one that already belongs to a user is refused: users are never merged.  so is one that was
-- turned away, unless with a link, which somebody who may let people in has since sent them.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.use_sign_in_token
(
    _external_id TEXT,
    _token_hash BYTEA,
    _kind TEXT
)
RETURNS INTEGER
AS $$
DECLARE
    _token RECORD;
    _sign_in media.external_identity%ROWTYPE;
BEGIN
    -- the user first, as every function that changes their sign-ins does, and only then asked
    -- whether it can be used: of two arriving together, the second sees what the first did
    PERFORM 1
    FROM media.user u
    WHERE u.id = (SELECT t.user_id FROM media.sign_in_token t WHERE t.token_hash = _token_hash)
    FOR UPDATE;

    SELECT t.*
    INTO _token
    FROM media.get_sign_in_token(_token_hash, _kind) t;

    IF NOT FOUND THEN
        RAISE NOTICE 'the % is unknown, used, or too old', _kind;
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

    IF _sign_in.user_id IS NOT NULL OR (_sign_in.rejected_at IS NOT NULL AND _kind = 'code') THEN
        RAISE NOTICE 'sign-in % belongs to a user, or was turned away', _external_id;
        RETURN 15;
    END IF;

    UPDATE media.sign_in_token t
    SET used_at = NOW()
    WHERE t.id = _token.id;

    UPDATE media.external_identity ei
    SET user_id = _token.user_id,
        unconfirmed = EXISTS (SELECT 1 FROM media.external_identity other WHERE other.user_id = _token.user_id),
        rejected_at = NULL,
        rejected_by = NULL,
        modified = NOW()
    WHERE ei.external_id = _external_id;

    -- it may have been good for a week, when nobody had signed in as them yet
    UPDATE media.sign_in_token t
    SET expires = NOW()
    WHERE t.user_id = _token.user_id
        AND t.kind = 'link'
        AND t.used_at IS NULL
        AND t.expires > NOW();

    -- somebody set up ahead of time has a name and an address, and nothing else
    UPDATE media.user u
    SET given_name = COALESCE(u.given_name, _sign_in.given_name),
        surname = COALESCE(u.surname, _sign_in.surname),
        picture_url = COALESCE(u.picture_url, _sign_in.picture),
        modified = NOW()
    WHERE u.id = _token.user_id;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES
    (
        _token.user_id,
        CASE _kind WHEN 'link' THEN 'user.use_sign_in_link' ELSE 'user.add_sign_in' END,
        'user',
        _token.user_id,
        JSONB_BUILD_OBJECT('externalId', _external_id, 'email', _sign_in.email, 'tokenId', _token.id, 'madeBy', _token.created_by)
    );

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.use_sign_in_token
    TO maw_media;
