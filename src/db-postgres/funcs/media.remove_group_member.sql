-- takes somebody out of a group that belongs to a person: its owner removing them, or
-- themselves leaving.  who is in a site group is for media.set_user_groups.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.remove_group_member
(
    _user_id UUID,
    _group_id UUID,
    _member_id UUID
)
RETURNS INTEGER
AS $$
BEGIN
    DELETE FROM media.user_group ug
    USING media.group g, media.user caller
    WHERE g.id = ug.group_id
        AND ug.group_id = _group_id
        AND ug.user_id = _member_id
        AND g.kind = 'normal'
        AND g.owner_id IS NOT NULL
        AND _user_id IN (g.owner_id, _member_id)
        AND caller.id = _user_id
        AND caller.disabled_at IS NULL;

    IF NOT FOUND THEN
        RAISE NOTICE 'user % may not take user % out of group %, or they are not in it', _user_id, _member_id, _group_id;
        RETURN 2;
    END IF;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    SELECT _user_id, 'group.remove_member', 'group', _group_id, JSONB_BUILD_OBJECT('userId', u.id, 'name', u.name)
    FROM media.user u
    WHERE u.id = _member_id;

    PERFORM media.mark_access_changed(ARRAY[_member_id]);

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.remove_group_member
    TO maw_media;
