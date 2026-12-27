-- sets the site groups a user is in, replacing the ones they are in now.  groups that
-- belong to somebody are neither given nor taken here: they are their owner's to run.
--
-- groups that stay are left alone, so they keep saying when and by whom they were given.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.set_user_groups
(
    _user_id UUID,
    _target_user_id UUID,
    _group_ids UUID[]
)
RETURNS INTEGER
AS $$
DECLARE
    _status INTEGER;
    _before UUID[];
BEGIN
    IF NOT media.has_permission(_user_id, 'user:manage') THEN
        RAISE NOTICE 'user % may not manage users', _user_id;
        RETURN 1;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM media.user u WHERE u.id = _target_user_id) THEN
        RAISE NOTICE 'there is no user %', _target_user_id;
        RETURN 2;
    END IF;

    IF _user_id = _target_user_id THEN
        RAISE NOTICE 'user % may not change their own access', _user_id;
        RETURN 3;
    END IF;

    IF NOT media.can_manage_user(_user_id, _target_user_id) THEN
        RAISE NOTICE 'user % may not manage user %', _user_id, _target_user_id;
        RETURN 4;
    END IF;

    _group_ids := COALESCE(_group_ids, ARRAY[]::UUID[]);
    _status := media.check_user_groups(_target_user_id, _group_ids);

    IF _status <> 0 THEN
        RETURN _status;
    END IF;

    SELECT COALESCE(ARRAY_AGG(g.id), ARRAY[]::UUID[])
    INTO _before
    FROM media.user_group ug
    INNER JOIN media.group g
        ON g.id = ug.group_id
    WHERE ug.user_id = _target_user_id
        AND g.owner_id IS NULL;

    IF _before @> _group_ids AND _before <@ _group_ids THEN
        RETURN 0;
    END IF;

    DELETE FROM media.user_group ug
    WHERE ug.user_id = _target_user_id
        AND ug.group_id = ANY(_before)
        AND ug.group_id <> ALL(_group_ids);

    INSERT INTO media.user_group (user_id, group_id, created, created_by)
    SELECT _target_user_id, g.id, NOW(), _user_id
    FROM media.group g
    WHERE g.id = ANY(_group_ids)
        AND g.id <> ALL(_before);

    PERFORM media.mark_access_changed(ARRAY[_target_user_id]);

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES
    (
        _user_id,
        'user.set_groups',
        'user',
        _target_user_id,
        JSONB_BUILD_OBJECT('from', media.describe_groups(_before), 'to', media.describe_groups(_group_ids))
    );

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.set_user_groups
    TO maw_media;
