-- whether a user may do one thing.  for the start of a function that changes something,
-- where media.get_is_admin is for what stays with admins.
--
-- this is about the library.  what somebody owns is theirs without it, and it does not
-- reach what somebody else owns: see docs/content-management.md, section 3.1
CREATE OR REPLACE FUNCTION media.has_permission
(
    _user_id UUID,
    _permission TEXT
)
RETURNS BOOLEAN
AS $$
BEGIN
    -- a misspelt one would otherwise work for admins and refuse everybody else, which
    -- is the kind of mistake nobody who tests as an admin ever sees
    IF NOT EXISTS (SELECT 1 FROM media.permission p WHERE p.code = _permission) THEN
        RAISE EXCEPTION 'there is no permission named %', _permission;
    END IF;

    RETURN _permission = ANY(media.get_user_permissions(_user_id));
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.has_permission
    TO maw_media;
