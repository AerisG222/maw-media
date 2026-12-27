-- whose user a link or code would add a sign-in to, so they can be named before it is used.
-- no rows for one that can not be used: unknown, of the other kind, used, too old, for a
-- disabled user, or a link from somebody who may no longer manage them.
--
-- that last is asked again here and not only when it was made.  otherwise somebody who may
-- only let people in could keep a link, wait for the user to be made an admin, and use it.
CREATE OR REPLACE FUNCTION media.get_sign_in_token
(
    _token_hash BYTEA,
    _kind TEXT
)
RETURNS TABLE
(
    id UUID,
    user_id UUID,
    user_name TEXT,
    created_by UUID
)
AS $$
BEGIN
    RETURN QUERY
    SELECT
        t.id,
        t.user_id,
        u.name,
        t.created_by
    FROM media.sign_in_token t
    INNER JOIN media.user u
        ON u.id = t.user_id
    WHERE t.token_hash = _token_hash
        AND t.kind = _kind
        AND t.used_at IS NULL
        AND t.expires > NOW()
        AND u.disabled_at IS NULL
        AND (t.kind = 'code' OR media.can_manage_user(t.created_by, t.user_id));
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_sign_in_token
    TO maw_media;
