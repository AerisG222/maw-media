-- who let in each user that came by an invitation, or joined by a view only link, for whoever
-- manages users.  they were not
-- asked, so this is how they can tell.
--
-- a user made by accepting one has the same created as its accepted_at, both being the start
-- of that transaction, and so has one made by joining.  one accepted by somebody who was here
-- already let nobody in.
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
        ON inviter.id = i.created_by

    UNION ALL

    SELECT
        u.id,
        maker.id,
        maker.name
    FROM media.user u
    INNER JOIN media.share_link_join j
        ON j.user_id = u.id
        AND j.created = u.created
    INNER JOIN media.share_link sl
        ON sl.id = j.link_id
    INNER JOIN media.user maker
        ON maker.id = sl.created_by;
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_inviters
    TO maw_media;
