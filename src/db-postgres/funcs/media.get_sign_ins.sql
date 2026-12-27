-- every sign-in, for managing users: with user_id, one of that user's; without, somebody
-- waiting to be let in, or turned away when rejected_at is set.  no rows for a caller who
-- may not.
--
-- email_user_id is another user with the same address as one that is waiting.  it is a
-- warning that the two need telling apart, not a suggestion that they are the same person.
--
-- is_confirmed is false for one added to somebody who already had another, until they say
-- it was them: see tables/media.external_identity.sql.

-- 2026-12-27 - add is_confirmed
DROP FUNCTION IF EXISTS media.get_sign_ins(UUID);

CREATE OR REPLACE FUNCTION media.get_sign_ins
(
    _user_id UUID
)
RETURNS TABLE
(
    external_id TEXT,
    user_id UUID,
    name TEXT,
    email TEXT,
    email_verified BOOLEAN,
    picture_url TEXT,
    created TIMESTAMPTZ,
    rejected_at TIMESTAMPTZ,
    email_user_id UUID,
    is_confirmed BOOLEAN
)
AS $$
BEGIN
    IF NOT media.has_permission(_user_id, 'user:manage') THEN
        RETURN;
    END IF;

    RETURN QUERY
    SELECT
        ei.external_id,
        ei.user_id,
        ei.name,
        ei.email,
        COALESCE(ei.email_verified, FALSE),
        ei.picture,
        ei.created,
        ei.rejected_at,
        u.id,
        NOT ei.unconfirmed
    FROM media.external_identity ei
    LEFT OUTER JOIN media.user u
        ON ei.user_id IS NULL
        AND LOWER(u.email) = LOWER(ei.email)
    ORDER BY
        ei.created,
        ei.external_id;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_sign_ins
    TO maw_media;
