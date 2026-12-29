-- whether somebody looking through a view only link may sign in to keep access: the one place
-- this is decided.
--
-- not once the category's owner is disabled.  the link goes on showing it, but nobody new should
-- be let in by somebody who is no longer let in themselves: as with media.get_can_invite
CREATE OR REPLACE FUNCTION media.get_share_link_can_join
(
    _id UUID
)
RETURNS BOOLEAN
AS $$
BEGIN
    RETURN EXISTS
    (
        SELECT 1
        FROM media.share_link sl
        INNER JOIN media.category c
            ON c.id = sl.category_id
        LEFT OUTER JOIN media.user o
            ON o.id = c.owner_id
        WHERE sl.id = _id
            AND sl.can_join
            AND o.disabled_at IS NULL
            AND media.get_share_link_state(sl.id) = 'working'
    );
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_share_link_can_join
    TO maw_media;
