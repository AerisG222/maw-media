-- deletes a site group, and with it who was in it.  admins only.
--
-- not while a category is shared with it or a photo restricted to it.  a category left with
-- no group is hidden from everybody, and a photo left with none is *not* restricted, so
-- both have to be dealt with first.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.delete_group
(
    _user_id UUID,
    _group_id UUID
)
RETURNS INTEGER
AS $$
DECLARE
    _before TEXT;
BEGIN
    IF NOT media.get_is_admin(_user_id) THEN
        RAISE NOTICE 'user % is not an admin', _user_id;
        RETURN 1;
    END IF;

    SELECT g.name
    INTO _before
    FROM media.group g
    WHERE g.id = _group_id
        AND g.owner_id IS NULL
    FOR UPDATE;

    IF NOT FOUND THEN
        RAISE NOTICE 'there is no site group %', _group_id;
        RETURN 2;
    END IF;

    -- found by its name, here and by the publisher
    IF _group_id = media.get_admin_group_id() THEN
        RAISE NOTICE 'the admin group cannot be changed';
        RETURN 4;
    END IF;

    IF EXISTS (SELECT 1 FROM media.category_group cg WHERE cg.group_id = _group_id)
        OR EXISTS (SELECT 1 FROM media.media_group mg WHERE mg.group_id = _group_id)
    THEN
        RAISE NOTICE 'group % is still in use', _group_id;
        RETURN 10;
    END IF;

    -- somebody asking to share with it, or who once did
    DELETE FROM media.share_request sr
    WHERE sr.group_id = _group_id;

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
    ON FUNCTION media.delete_group
    TO maw_media;
