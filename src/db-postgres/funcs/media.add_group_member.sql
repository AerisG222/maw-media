-- puts somebody in a group that belongs to the caller, which shows them everything shared
-- with it.  only somebody the caller knows: media.get_people.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.add_group_member
(
    _user_id UUID,
    _group_id UUID,
    _member_id UUID
)
RETURNS INTEGER
AS $$
DECLARE
    _before TEXT;
BEGIN
    SELECT g.name
    INTO _before
    FROM media.group g
    INNER JOIN media.user u
        ON u.id = g.owner_id
    WHERE g.id = _group_id
        AND g.owner_id = _user_id
        AND g.kind = 'normal'
        AND u.disabled_at IS NULL
    FOR UPDATE OF g;

    IF NOT FOUND THEN
        RAISE NOTICE 'user % has no group %', _user_id, _group_id;
        RETURN 2;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM media.get_people(_user_id) p WHERE p.id = _member_id) THEN
        RAISE NOTICE 'user % does not know user %', _user_id, _member_id;
        RETURN 2;
    END IF;

    INSERT INTO media.user_group (user_id, group_id, created, created_by)
    VALUES (_member_id, _group_id, NOW(), _user_id)
    ON CONFLICT (user_id, group_id) DO NOTHING;

    IF FOUND THEN
        INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
        SELECT _user_id, 'group.add_member', 'group', _group_id, JSONB_BUILD_OBJECT('userId', u.id, 'name', u.name)
        FROM media.user u
        WHERE u.id = _member_id;

        PERFORM media.mark_access_changed(ARRAY[_member_id]);
    END IF;

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.add_group_member
    TO maw_media;
