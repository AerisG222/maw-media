-- the invitations somebody has sent, the latest first, and what became of each.
--
-- never the token, which is not kept: one that was lost is revoked, and another made.
CREATE OR REPLACE FUNCTION media.get_invitations
(
    _user_id UUID
)
RETURNS TABLE
(
    id UUID,
    group_id UUID,
    group_name TEXT,
    email TEXT,
    created TIMESTAMPTZ,
    expires TIMESTAMPTZ,
    state TEXT,
    accepted_at TIMESTAMPTZ,
    accepted_by UUID,
    accepted_by_name TEXT
)
AS $$
    SELECT
        i.id,
        i.group_id,
        g.name,
        i.email,
        i.created,
        i.expires,
        CASE
            WHEN i.accepted_at IS NOT NULL THEN 'accepted'
            WHEN i.revoked_at IS NOT NULL THEN 'revoked'
            WHEN i.expires <= NOW() THEN 'expired'
            ELSE 'waiting'
        END,
        i.accepted_at,
        i.accepted_by,
        u.name
    FROM media.invitation i
    LEFT OUTER JOIN media.group g
        ON g.id = i.group_id
    LEFT OUTER JOIN media.user u
        ON u.id = i.accepted_by
    WHERE i.created_by = _user_id
    ORDER BY
        i.created DESC,
        i.id DESC;
$$ LANGUAGE sql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_invitations
    TO maw_media;
