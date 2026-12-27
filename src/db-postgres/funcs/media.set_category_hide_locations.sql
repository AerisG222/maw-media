-- says whether a category hides where its photos were taken.  what that covers:
-- media.user_located_media
--
--   0  done
--   2  the caller may not change this category, or there is no such category
--  10  one of its photos is the cover of a place, which tells everybody where it was taken
--
-- who may: media.can_change_category, with category:share, as it is about what those it is
-- shared with can see.  the numbers are the ones media.can_manage_user lists.
CREATE OR REPLACE FUNCTION media.set_category_hide_locations
(
    _user_id UUID,
    _category_id UUID,
    _hide BOOLEAN
)
RETURNS INTEGER
AS $$
BEGIN
    IF NOT media.can_change_category(_user_id, _category_id, 'category:share') THEN
        RAISE NOTICE 'user % may not change category %', _user_id, _category_id;
        RETURN 2;
    END IF;

    IF _hide AND EXISTS
    (
        SELECT 1
        FROM media.category_media cm
        INNER JOIN media.place p
            ON p.cover_media_id = cm.media_id
        WHERE cm.category_id = _category_id
    )
    THEN
        RAISE NOTICE 'a photo in category % is the cover of a place', _category_id;
        RETURN 10;
    END IF;

    -- modified, so that clients which sync ask again
    UPDATE media.category c
    SET hide_locations = _hide,
        modified = NOW(),
        modified_by = _user_id
    WHERE c.id = _category_id
        AND c.hide_locations <> _hide;

    IF FOUND THEN
        INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
        VALUES (_user_id, 'category.hide_locations', 'category', _category_id, JSONB_BUILD_OBJECT('hide', _hide));
    END IF;

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.set_category_hide_locations
    TO maw_media;
