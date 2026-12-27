-- makes a site group, with nobody in it.  admins only.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.create_group
(
    _user_id UUID,
    _group_id UUID,
    _name TEXT
)
RETURNS INTEGER
AS $$
BEGIN
    IF NOT media.get_is_admin(_user_id) THEN
        RAISE NOTICE 'user % is not an admin', _user_id;
        RETURN 1;
    END IF;

    IF EXISTS
    (
        SELECT 1
        FROM media.group x
        WHERE LOWER(TRIM(x.name)) = LOWER(TRIM(_name))
            AND x.owner_id IS NULL
    )
    THEN
        RAISE NOTICE 'there is already a group named %', _name;
        RETURN 9;
    END IF;

    INSERT INTO media.group (id, name, created, created_by)
    VALUES (_group_id, TRIM(_name), NOW(), _user_id);

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES (_user_id, 'group.create', 'group', _group_id, JSONB_BUILD_OBJECT('name', TRIM(_name)));

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.create_group
    TO maw_media;
