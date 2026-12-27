-- stops an invitation from working.  the caller's own, or anybody's for an admin.
--
-- one already accepted is not undone by this: whoever accepted it is a member of the group,
-- and has a user.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.revoke_invitation
(
    _user_id UUID,
    _id UUID
)
RETURNS INTEGER
AS $$
BEGIN
    UPDATE media.invitation i
    SET revoked_at = NOW()
    WHERE i.id = _id
        AND i.accepted_at IS NULL
        AND i.revoked_at IS NULL
        AND
        (
            media.get_is_admin(_user_id)
            OR
            (
                i.created_by = _user_id
                AND EXISTS (SELECT 1 FROM media.user u WHERE u.id = _user_id AND u.disabled_at IS NULL)
            )
        );

    IF NOT FOUND THEN
        RAISE NOTICE 'user % has no invitation % waiting', _user_id, _id;
        RETURN 2;
    END IF;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES (_user_id, 'invitation.revoke', 'invitation', _id, '{}'::JSONB);

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.revoke_invitation
    TO maw_media;
