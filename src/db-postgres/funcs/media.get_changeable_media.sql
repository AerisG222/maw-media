-- which of these media a user may change, given the permission that kind of change needs.
--
-- the one place this is decided.  docs/content-management.md, section 3.1:
--
--   an admin                 any media, including one hidden from them
--   whoever owns the media   theirs, while they can see it
--   whoever has _permission  the library's, that they can see
--
-- owning a category does not reach the photos in it that belong to somebody else, or to the
-- library.  a permission does not reach a photo somebody owns, in whichever category.
--
-- an id that names nothing is left out, and so cannot be told from one the caller may not
-- change.  nothing at all for anybody disabled.
--
-- takes a list so that a bulk change asks once, rather than once for each photo.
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
        INNER JOIN media.media m
            ON m.id = um.media_id
        WHERE um.user_id = _user_id
            AND um.media_id = ANY(_media_ids)
            AND (m.owner_id = _user_id OR (m.owner_id IS NULL AND _has_permission))
    );
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_changeable_media
    TO maw_media;
