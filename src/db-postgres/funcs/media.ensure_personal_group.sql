-- the group with only this user in it, made now if there is none yet.  what it is for:
-- tables/media.group.sql.
--
-- made when somebody first owns something rather than with every user, as most never will,
-- and every group a user is in adds to what media.user_media has to join.
--
-- called only by other functions, which have decided that the caller may.
CREATE OR REPLACE FUNCTION media.ensure_personal_group
(
    _user_id UUID
)
RETURNS UUID
AS $$
DECLARE
    _group_id UUID;
BEGIN
    INSERT INTO media.group (id, name, created, created_by, owner_id, kind)
    VALUES (uuidv7(), 'personal', NOW(), _user_id, _user_id, 'personal')
    ON CONFLICT (owner_id) WHERE kind = 'personal' DO NOTHING;

    SELECT g.id
    INTO STRICT _group_id
    FROM media.group g
    WHERE g.owner_id = _user_id
        AND g.kind = 'personal';

    INSERT INTO media.user_group (user_id, group_id, created, created_by)
    VALUES (_user_id, _group_id, NOW(), _user_id)
    ON CONFLICT (user_id, group_id) DO NOTHING;

    RETURN _group_id;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.ensure_personal_group
    TO maw_media;
