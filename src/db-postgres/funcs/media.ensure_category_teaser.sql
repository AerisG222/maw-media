-- gives a category a photo to stand for it if it has none, as without one it is in no listing.
-- the earliest that is not restricted: see media.set_category_teaser.
--
-- called only by the functions that put photos into a category or take them out.
CREATE OR REPLACE FUNCTION media.ensure_category_teaser
(
    _user_id UUID,
    _category_id UUID
)
RETURNS VOID
AS $$
BEGIN
    UPDATE media.category_media cm
    SET is_teaser = TRUE,
        modified = NOW(),
        modified_by = _user_id
    WHERE cm.category_id = _category_id
        AND NOT EXISTS
        (
            SELECT 1
            FROM media.category_media t
            WHERE t.category_id = _category_id
                AND t.is_teaser
        )
        AND cm.media_id =
        (
            SELECT first.media_id
            FROM media.category_media first
            INNER JOIN media.media m
                ON m.id = first.media_id
            WHERE first.category_id = _category_id
                AND NOT EXISTS (SELECT 1 FROM media.media_group mg WHERE mg.media_id = first.media_id)
            ORDER BY
                m.created,
                first.slug
            LIMIT 1
        );
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.ensure_category_teaser
    TO maw_media;
