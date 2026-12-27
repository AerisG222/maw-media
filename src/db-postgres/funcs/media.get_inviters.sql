-- who let in each user that came by an invitation, for whoever manages users.  they were not
-- asked, so this is how they can tell.
--
-- a user made by accepting one has the same created as its accepted_at, both being the start
-- of that transaction.  one accepted by somebody who was here already let nobody in.
--
-- apart from media.get_users because the api before this one reads that.
--
-- no rows for anybody without user:manage.
CREATE OR REPLACE FUNCTION media.get_inviters
(
    _user_id UUID
)
RETURNS TABLE
(
    user_id UUID,
    invited_by UUID,
    invited_by_name TEXT
)
AS $$
BEGIN
    IF NOT media.has_permission(_user_id, 'user:manage') THEN
        RETURN;
    END IF;

    RETURN QUERY
    SELECT
        u.id,
        inviter.id,
        inviter.name
    FROM media.user u
    INNER JOIN media.invitation i
        ON i.accepted_by = u.id
        AND i.accepted_at = u.created
    INNER JOIN media.user inviter
        ON inviter.id = i.created_by;
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_inviters
    TO maw_media;
