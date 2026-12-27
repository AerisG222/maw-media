-- renames a site group.  admins only.
--
-- the publisher finds groups by name, so a script of its that uses the old one will fail.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.update_group
(
    _user_id UUID,
    _group_id UUID,
    _name TEXT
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

    IF EXISTS
    (
        SELECT 1
        FROM media.group x
        WHERE LOWER(TRIM(x.name)) = LOWER(TRIM(_name))
            AND x.owner_id IS NULL
            AND x.id <> _group_id
    )
    THEN
        RAISE NOTICE 'there is already a group named %', _name;
        RETURN 9;
    END IF;

    IF _before = TRIM(_name) THEN
        RETURN 0;
    END IF;

    UPDATE media.group g
    SET name = TRIM(_name)
    WHERE g.id = _group_id;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES (_user_id, 'group.update', 'group', _group_id, JSONB_BUILD_OBJECT
    (
        'from', JSONB_BUILD_OBJECT('name', _before),
        'to', JSONB_BUILD_OBJECT('name', TRIM(_name))
    ));

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.update_group
    TO maw_media;
