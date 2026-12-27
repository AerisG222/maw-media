-- somebody removing one of the ways they sign in, though never the last.  _external_id is the
-- one they are using, which can be the one to remove.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.remove_own_sign_in
(
    _external_id TEXT,
    _target_external_id TEXT
)
RETURNS INTEGER
AS $$
DECLARE
    _user_id UUID;
    _unconfirmed BOOLEAN;
BEGIN
    -- locked, so that two removed at once do not leave none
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

    IF _unconfirmed AND _external_id <> _target_external_id THEN
        RAISE NOTICE 'sign-in % has not been confirmed', _external_id;
        RETURN 17;
    END IF;

    IF NOT EXISTS
    (
        SELECT 1
        FROM media.external_identity ei
        WHERE ei.user_id = _user_id
            AND ei.external_id <> _target_external_id
    )
    THEN
        RAISE NOTICE 'sign-in % is the only one user % has', _target_external_id, _user_id;
        RETURN 16;
    END IF;

    RETURN media.remove_sign_in(_user_id, _user_id, _target_external_id);
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.remove_own_sign_in
    TO maw_media;
