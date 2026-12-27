-- deletes a group that belongs to the caller, and what being in it let people see.
--
-- not while a photo is restricted to it: one left with no groups is *not* restricted, so
-- this would show it to everybody its category is shared with.  a category is no such
-- problem, as its owner always keeps it - unlike a site group, see media.delete_group.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.delete_own_group
(
    _user_id UUID,
    _group_id UUID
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

    -- the second is one of the library's, shared with it by an admin.  nothing says that one
    -- would still have a group
    IF EXISTS (SELECT 1 FROM media.media_group mg WHERE mg.group_id = _group_id)
        OR EXISTS
        (
            SELECT 1
            FROM media.category_group cg
            WHERE cg.group_id = _group_id
                AND NOT EXISTS
                (
                    SELECT 1
                    FROM media.category_group other
                    WHERE other.category_id = cg.category_id
                        AND other.group_id <> _group_id
                )
        )
    THEN
        RAISE NOTICE 'group % is still in use', _group_id;
        RETURN 10;
    END IF;

    PERFORM media.mark_access_changed(ARRAY(SELECT ug.user_id FROM media.user_group ug WHERE ug.group_id = _group_id));

    DELETE FROM media.category_group cg
    WHERE cg.group_id = _group_id;

    DELETE FROM media.user_group ug
    WHERE ug.group_id = _group_id;

    PERFORM media.close_group_invitations(_group_id);

    DELETE FROM media.group g
    WHERE g.id = _group_id;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES (_user_id, 'group.delete', 'group', _group_id, JSONB_BUILD_OBJECT('name', _before));

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.delete_own_group
    TO maw_media;
