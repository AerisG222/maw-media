-- whether somebody may invite people, to this group or, when it is null, to none:
--
--   whoever may share (media.get_can_share)   to a group of their own, or to none
--   whoever has user:manage                   to a site group as well, or to none
--
-- never to the admin group, which goes with the admin role.  so invited friends cannot invite
-- anybody themselves: they own nothing.
CREATE OR REPLACE FUNCTION media.get_can_invite
(
    _user_id UUID,
    _group_id UUID
)
RETURNS BOOLEAN
AS $$
DECLARE
    _can_share BOOLEAN = media.get_can_share(_user_id);
    _can_manage BOOLEAN = media.has_permission(_user_id, 'user:manage');
BEGIN
    IF _group_id IS NULL THEN
        RETURN _can_share OR _can_manage;
    END IF;

    RETURN EXISTS
    (
        SELECT 1
        FROM media.group g
        WHERE g.id = _group_id
            AND g.kind = 'normal'
            AND
            (
                (g.owner_id = _user_id AND _can_share)
                OR
                (g.owner_id IS NULL AND _can_manage AND g.id IS DISTINCT FROM media.get_admin_group_id())
            )
    );
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_can_invite
    TO maw_media;
