-- makes a group that belongs to the caller, with nobody in it.  they need not be: they see
-- what is theirs anyway.  media.create_group makes the site's.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.create_own_group
(
    _user_id UUID,
    _group_id UUID,
    _name TEXT
)
RETURNS INTEGER
AS $$
BEGIN
    IF NOT media.get_can_share(_user_id) THEN
        RAISE NOTICE 'user % may not make groups', _user_id;
        RETURN 1;
    END IF;

    INSERT INTO media.group (id, name, created, created_by, owner_id)
    VALUES (_group_id, TRIM(_name), NOW(), _user_id, _user_id)
    ON CONFLICT (owner_id, LOWER(TRIM(name))) WHERE kind = 'normal' DO NOTHING;

    IF NOT FOUND THEN
        RAISE NOTICE 'user % already has a group named %', _user_id, _name;
        RETURN 9;
    END IF;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES (_user_id, 'group.create', 'group', _group_id, JSONB_BUILD_OBJECT('name', TRIM(_name)));

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.create_own_group
    TO maw_media;
