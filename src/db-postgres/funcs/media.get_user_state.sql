-- who a sign-in belongs to.
--
-- do not add columns: the api needs exactly these, so the one still running while a
-- schema deploy goes out would refuse everybody.  see media.get_user_permissions
CREATE OR REPLACE FUNCTION media.get_user_state
(
    _external_id TEXT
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
BEGIN
    RETURN QUERY
    SELECT
        ei.external_id,
        ei.modified AS external_profile_last_updated,
        -- withheld for a disabled user, who is then no different to the api from one
        -- nobody has activated: every route and file refuses a caller without it
        CASE WHEN u.disabled_at IS NULL THEN ei.user_id END,
        u.modified AS user_last_updated,
        media.get_is_admin(ei.user_id) AS is_admin
    FROM media.external_identity ei
    LEFT OUTER JOIN media.user u
        ON u.id = ei.user_id
    WHERE
        ei.external_id = _external_id;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_user_state
    TO maw_media;
