-- which of these media a user may change, given the permission that kind of change needs.
--
-- the one place this is decided.  docs/content-management.md, section 3.1:
--
--   an admin                 any media, including one hidden from them
--   whoever created a        those in it that they can see.  any one category holding the
--   category holding it      media is enough: before 2026-12-27 setting one gps override
--                            looked at one of them, picked by chance
--   whoever has _permission  those they can see
--
-- an id that names nothing is left out, and so cannot be told from one the caller may not
-- change.  nothing at all for anybody disabled.
--
-- takes a list so that a bulk change asks once, rather than once for each photo.
--
-- until media.media has an owner (phase 4) everything belongs to the library, so the
-- permission reaches all of it.  then it must not reach what somebody else owns.
CREATE OR REPLACE FUNCTION media.get_changeable_media
(
    _user_id UUID,
    _media_ids UUID[],
    _permission TEXT
)
RETURNS UUID[]
AS $$
DECLARE
    _has_permission BOOLEAN;
BEGIN
    IF media.get_is_admin(_user_id) THEN
        RETURN ARRAY(SELECT m.id FROM media.media m WHERE m.id = ANY(_media_ids));
    END IF;

    IF NOT EXISTS (SELECT 1 FROM media.user u WHERE u.id = _user_id AND u.disabled_at IS NULL) THEN
        RETURN ARRAY[]::UUID[];
    END IF;

    _has_permission := media.has_permission(_user_id, _permission);

    RETURN ARRAY
    (
        SELECT DISTINCT um.media_id
        FROM media.user_media um
        INNER JOIN media.category c
            ON c.id = um.category_id
        WHERE um.user_id = _user_id
            AND um.media_id = ANY(_media_ids)
            AND (_has_permission OR c.created_by = _user_id)
    );
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_changeable_media
    TO maw_media;
