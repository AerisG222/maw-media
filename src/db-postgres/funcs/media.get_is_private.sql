-- whether a media must not be shown to everybody who is signed in, as the cover of a place
-- would be:
--
--   it is restricted to some of the groups that see its category
--   it belongs to somebody.  only the library's may be a cover, or whoever has place:edit
--   could publish Anna's photos to people she did not choose
--   its category hides locations.  a cover says where it was taken
CREATE OR REPLACE FUNCTION media.get_is_private
(
    _media_id UUID
)
RETURNS BOOLEAN
AS $$
    SELECT EXISTS (SELECT 1 FROM media.media_group mg WHERE mg.media_id = _media_id)
        OR EXISTS (SELECT 1 FROM media.media m WHERE m.id = _media_id AND m.owner_id IS NOT NULL)
        OR EXISTS
        (
            SELECT 1
            FROM media.category_media cm
            INNER JOIN media.category c
                ON c.id = cm.category_id
            WHERE cm.media_id = _media_id
                AND c.hide_locations
        );
$$ LANGUAGE sql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_is_private
    TO maw_media;
