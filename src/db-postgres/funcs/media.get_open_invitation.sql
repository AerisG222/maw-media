-- the invitation a token is for, if it can be used.  no rows for one that is unknown,
-- accepted, revoked or too old, or whose sender may no longer invite people to that group.
--
-- that last is asked again here and not only when it was made, so that disabling somebody, or
-- taking away what let them invite, stops what they had already sent.
CREATE OR REPLACE FUNCTION media.get_open_invitation
(
    _token_hash BYTEA
)
RETURNS TABLE
(
    id UUID,
    created_by UUID,
    created_by_name TEXT,
    group_id UUID,
    group_name TEXT,
    email TEXT,
    -- whether there is anything to see yet
    has_photos BOOLEAN
)
AS $$
BEGIN
    RETURN QUERY
    SELECT
        i.id,
        i.created_by,
        u.name,
        i.group_id,
        g.name,
        i.email,
        EXISTS (SELECT 1 FROM media.category_group cg WHERE cg.group_id = i.group_id)
    FROM media.invitation i
    INNER JOIN media.user u
        ON u.id = i.created_by
    LEFT OUTER JOIN media.group g
        ON g.id = i.group_id
    WHERE i.token_hash = _token_hash
        AND i.accepted_at IS NULL
        AND i.revoked_at IS NULL
        AND i.expires > NOW()
        AND media.get_can_invite(i.created_by, i.group_id);
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_open_invitation
    TO maw_media;
