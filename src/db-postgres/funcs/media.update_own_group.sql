-- renames a group that belongs to the caller.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.update_own_group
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

    IF EXISTS
    (
        SELECT 1
        FROM media.group x
        WHERE LOWER(TRIM(x.name)) = LOWER(TRIM(_name))
            AND x.owner_id = _user_id
            AND x.kind = 'normal'
            AND x.id <> _group_id
    )
    THEN
        RAISE NOTICE 'user % already has a group named %', _user_id, _name;
        RETURN 9;
    END IF;

    IF _before = TRIM(_name) THEN
        RETURN 0;
    END IF;

    UPDATE media.group g
    SET name = TRIM(_name)
    WHERE g.id = _group_id;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES (_user_id, 'group.update', 'group', _group_id, JSONB_BUILD_OBJECT('from', _before, 'to', TRIM(_name)));

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.update_own_group
    TO maw_media;
