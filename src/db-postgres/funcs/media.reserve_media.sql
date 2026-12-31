-- locks photos that are on their way into a category, and says whether they may go there: a photo
-- is in one category at most, or waiting for one.  false when one of these is in another, or
-- waits for it.  one that was declined there is free.
--
-- unique indexes see to each half of that by themselves, but nothing sees to both but this: no
-- index can tell that a photo waiting for one category is in another.  so whatever puts a photo
-- in either table asks here first.  the lock is what makes the answer hold until the caller is
-- done.
--
-- the caller has locked the category already.  always in that order, or two could wait for each
-- other.
CREATE OR REPLACE FUNCTION media.reserve_media
(
    _category_id UUID,
    _media_ids UUID[]
)
RETURNS BOOLEAN
AS $$
BEGIN
    PERFORM 1 FROM media.media m WHERE m.id = ANY(_media_ids) ORDER BY m.id FOR NO KEY UPDATE;

    RETURN NOT EXISTS
        (
            SELECT 1
            FROM media.category_media cm
            WHERE cm.media_id = ANY(_media_ids)
                AND cm.category_id <> _category_id
        )
        AND NOT EXISTS
        (
            SELECT 1
            FROM media.category_submission s
            WHERE s.media_id = ANY(_media_ids)
                AND s.category_id <> _category_id
                AND s.declined_at IS NULL
        );
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.reserve_media
    TO maw_media;
