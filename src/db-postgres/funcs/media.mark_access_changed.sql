-- notes that what these people may see has changed in a way category.modified will not tell
-- them, so that a client which syncs by it knows to start over.
--
--   gaining a category that was there already: its modified is older than their last sync
--   losing one: it is simply not in the answer any more
--
-- not for a category being shared with somebody new, which bumps its modified, nor for a
-- photo being restricted.
--
-- called only by the functions that change such things.
CREATE OR REPLACE FUNCTION media.mark_access_changed
(
    _user_ids UUID[]
)
RETURNS VOID
AS $$
    UPDATE media.user u
    SET access_changed = NOW()
    WHERE u.id = ANY(_user_ids);
$$ LANGUAGE sql;

GRANT EXECUTE
    ON FUNCTION media.mark_access_changed
    TO maw_media;
