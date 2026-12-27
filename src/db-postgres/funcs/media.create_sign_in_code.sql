-- makes a code for somebody adding another way to sign in to their own user, good for ten
-- minutes.  a new one ends the last.
--
-- _external_id is the sign-in they are using.  the api has checked that they really signed in
-- with it just now, rather than sat down at a computer somebody left open.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.create_sign_in_code
(
    _external_id TEXT,
    _id UUID,
    _token_hash BYTEA
)
RETURNS INTEGER
AS $$
DECLARE
    _user_id UUID;
    _unconfirmed BOOLEAN;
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

    UPDATE media.sign_in_token t
    SET expires = NOW()
    WHERE t.user_id = _user_id
        AND t.kind = 'code'
        AND t.used_at IS NULL
        AND t.expires > NOW();

    INSERT INTO media.sign_in_token (id, kind, token_hash, user_id, created, created_by, expires)
    VALUES (_id, 'code', _token_hash, _user_id, NOW(), _user_id, NOW() + INTERVAL '10 minutes');

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.create_sign_in_code
    TO maw_media;
