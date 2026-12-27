-- the ways somebody can sign in, for themselves.  _external_id is the one they are using.
-- no rows for a sign-in that has not been let in, or a disabled user.
CREATE OR REPLACE FUNCTION media.get_own_sign_ins
(
    _external_id TEXT
)
RETURNS TABLE
(
    external_id TEXT,
    name TEXT,
    email TEXT,
    created TIMESTAMPTZ,
    is_current BOOLEAN,
    is_confirmed BOOLEAN
)
AS $$
BEGIN
    RETURN QUERY
    SELECT
        ei.external_id,
        ei.name,
        ei.email,
        ei.created,
        ei.external_id = _external_id,
        NOT ei.unconfirmed
    FROM media.external_identity me
    INNER JOIN media.user u
        ON u.id = me.user_id
        AND u.disabled_at IS NULL
    INNER JOIN media.external_identity ei
        ON ei.user_id = u.id
    WHERE me.external_id = _external_id
    ORDER BY
        ei.created,
        ei.external_id;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_own_sign_ins
    TO maw_media;
