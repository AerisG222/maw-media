-- locks the uploads that photos on their way into a category were made from, and says whether
-- those may be this category's: the same person's same file is kept once in each.  false when the
-- category has another copy of one, or two of these are copies of each other.
--
-- a copy that was taken out of the category still counts as the category's, as its upload says
-- which category it was last in.
--
-- called before the category is locked, by whatever puts a photo that exists already into one.
-- always in that order, as media.complete_processing_task has the upload first, or the two could
-- wait for each other.
CREATE OR REPLACE FUNCTION media.reserve_uploads
(
    _category_id UUID,
    _media_ids UUID[]
)
RETURNS BOOLEAN
AS $$
BEGIN
    PERFORM 1 FROM media.upload up WHERE up.media_id = ANY(_media_ids) ORDER BY up.id FOR UPDATE;

    RETURN NOT EXISTS
    (
        SELECT 1
        FROM media.upload up
        INNER JOIN media.upload o
            ON o.user_id = up.user_id
            AND o.sha256 = up.sha256
            AND o.status = 'received'
            AND o.id <> up.id
        WHERE up.media_id = ANY(_media_ids)
            AND (o.category_id = _category_id OR o.media_id = ANY(_media_ids))
    );
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.reserve_uploads
    TO maw_media;
