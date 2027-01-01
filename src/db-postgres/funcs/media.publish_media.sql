-- puts photos into a category, where everybody who sees it sees them.  those there already are
-- left alone.
--
--   0  done
--  10  one is the cover of a place, and this category hides where its photos were taken - see
--      media.set_category_hide_locations
--
-- called only by media.add_category_media, media.approve_category_media and
-- media.move_category_media, which have checked that the caller may, asked media.reserve_uploads,
-- locked the category, and seen to the photos being in no other.  they also see to its teaser,
-- once they know whether these are to be restricted.
CREATE OR REPLACE FUNCTION media.publish_media
(
    _user_id UUID,
    _category_id UUID,
    _media_ids UUID[]
)
RETURNS INTEGER
AS $$
DECLARE
    _next RECORD;
    _slug TEXT;
    _number INTEGER;
BEGIN
    IF EXISTS
    (
        SELECT 1
        FROM media.category c
        CROSS JOIN media.place p
        WHERE c.id = _category_id
            AND c.hide_locations
            AND p.cover_media_id = ANY(_media_ids)
    )
    THEN
        RAISE NOTICE 'a photo to add to category % is the cover of a place', _category_id;
        RETURN 10;
    END IF;

    FOR _next IN
        SELECT
            m.id,
            media.build_media_slug(m.id) AS slug
        FROM media.media m
        WHERE m.id = ANY(_media_ids)
            AND NOT EXISTS
            (
                SELECT 1
                FROM media.category_media cm
                WHERE cm.category_id = _category_id
                    AND cm.media_id = m.id
            )
        ORDER BY
            m.created,
            slug,
            m.id
    LOOP
        _slug := _next.slug;
        _number := 1;

        WHILE EXISTS (SELECT 1 FROM media.category_media cm WHERE cm.category_id = _category_id AND cm.slug = _slug)
        LOOP
            _number := _number + 1;
            _slug := _next.slug || '-' || _number;
        END LOOP;

        INSERT INTO media.category_media (category_id, media_id, slug, is_teaser, created, created_by, modified, modified_by)
        VALUES (_category_id, _next.id, _slug, FALSE, NOW(), _user_id, NOW(), _user_id);
    END LOOP;

    DELETE FROM media.category_submission s
    WHERE s.category_id = _category_id
        AND s.media_id = ANY(_media_ids);

    -- the file is this category's now, which is what sending it again is compared with
    UPDATE media.upload up
    SET category_id = _category_id,
        modified = NOW()
    WHERE up.media_id = ANY(_media_ids)
        AND up.category_id <> _category_id;

    -- clients that sync go by this
    UPDATE media.category c
    SET modified = NOW(),
        modified_by = _user_id
    WHERE c.id = _category_id;

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.publish_media
    TO maw_media;
