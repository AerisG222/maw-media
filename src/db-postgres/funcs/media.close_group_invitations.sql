-- lets go of the invitations to a group that is about to be deleted, and stops those still
-- waiting: without the group they would let somebody in to nothing.
--
-- called only by media.delete_group and media.delete_own_group.
CREATE OR REPLACE FUNCTION media.close_group_invitations
(
    _group_id UUID
)
RETURNS VOID
AS $$
    UPDATE media.invitation i
    SET group_id = NULL,
        revoked_at = CASE WHEN i.accepted_at IS NULL THEN COALESCE(i.revoked_at, NOW()) END
    WHERE i.group_id = _group_id;
$$ LANGUAGE sql;

GRANT EXECUTE
    ON FUNCTION media.close_group_invitations
    TO maw_media;
