-- puts photos that are in one category into another instead, all of them or none.  everything about
-- them stays, as all of it hangs on the photo: comments, favorites, people, corrections, and whose
-- it is.
--
--   0  done
--   1  the caller sees the other category, but does not decide about it
--   2  the caller does not decide about this category, or there is no such other one, or one of the
--      photos is not in this category, or is somebody else's
--   5  one is restricted to a group the other category is not shared with
--  10  one is the cover of a place, which the other category would hide the location of
--  26  the other category has a copy of one already
--
-- it takes being the one who decides for both, and, as in media.add_category_media, only photos
-- that are the caller's own: whoever owns a category may take somebody else's photo out of it, but
-- not show it to people of another.  an admin may move any, and is the only one who may move the
-- library's.
--
-- a restricted photo stays restricted.  a group of people in a restriction has to see the other
-- category too, or they would lose the photo without anybody having said so.  what keeps the photo
-- visible to whoever owns the category and to the admins is not something anybody chose, so that is
-- swapped for what the other category has: see media.set_media_groups, which adds it.
--
-- the numbers are among those in media.can_manage_user.
CREATE OR REPLACE FUNCTION media.move_category_media
(
    _user_id UUID,
    _category_id UUID,
    _media_ids UUID[],
    _to_category_id UUID
)
RETURNS INTEGER
AS $$
DECLARE
    _is_admin BOOLEAN;
    _is_free BOOLEAN;
    _restricted UUID[];
BEGIN
    _is_free := media.reserve_uploads(_to_category_id, _media_ids);

    -- in the same order whichever way the photos go, or two moves could wait for each other
    PERFORM 1
    FROM media.category c
    WHERE c.id IN (_category_id, _to_category_id)
    ORDER BY c.id
    FOR NO KEY UPDATE;

    PERFORM 1 FROM media.media m WHERE m.id = ANY(_media_ids) ORDER BY m.id FOR NO KEY UPDATE;

    IF NOT media.can_approve_media(_user_id, _category_id) THEN
        RAISE NOTICE 'user % does not decide about category %', _user_id, _category_id;
        RETURN 2;
    END IF;

    IF NOT media.can_approve_media(_user_id, _to_category_id) THEN
        RAISE NOTICE 'user % does not decide about category %', _user_id, _to_category_id;

        RETURN CASE
            WHEN EXISTS (SELECT 1 FROM media.user_category uc WHERE uc.category_id = _to_category_id AND uc.user_id = _user_id) THEN 1
            ELSE 2
        END;
    END IF;

    _is_admin := media.get_is_admin(_user_id);

    IF EXISTS
    (
        SELECT 1
        FROM UNNEST(_media_ids) AS r(id)
        LEFT OUTER JOIN media.category_media cm
            ON cm.media_id = r.id
            AND cm.category_id = _category_id
        LEFT OUTER JOIN media.media m
            ON m.id = cm.media_id
            AND (_is_admin OR m.owner_id = _user_id)
        WHERE m.id IS NULL
    )
    THEN
        RAISE NOTICE 'not all of these are for user % to move out of category %', _user_id, _category_id;
        RETURN 2;
    END IF;

    IF _category_id = _to_category_id THEN
        RETURN 0;
    END IF;

    IF EXISTS
    (
        SELECT 1
        FROM media.media_group mg
        INNER JOIN media.group g
            ON g.id = mg.group_id
        WHERE mg.media_id = ANY(_media_ids)
            AND g.kind = 'normal'
            AND g.id IS DISTINCT FROM media.get_admin_group_id()
            AND NOT EXISTS
            (
                SELECT 1
                FROM media.category_group cg
                WHERE cg.category_id = _to_category_id
                    AND cg.group_id = g.id
            )
    )
    THEN
        RAISE NOTICE 'a photo is restricted to a group category % is not shared with', _to_category_id;
        RETURN 5;
    END IF;

    IF NOT _is_free THEN
        RAISE NOTICE 'category % has a copy of one of these', _to_category_id;
        RETURN 26;
    END IF;

    -- publish_media asks too, but by then they would have left this category
    IF EXISTS
    (
        SELECT 1
        FROM media.category c
        CROSS JOIN media.place p
        WHERE c.id = _to_category_id
            AND c.hide_locations
            AND p.cover_media_id = ANY(_media_ids)
    )
    THEN
        RAISE NOTICE 'a photo to move to category % is the cover of a place', _to_category_id;
        RETURN 10;
    END IF;

    _restricted := ARRAY(SELECT DISTINCT mg.media_id FROM media.media_group mg WHERE mg.media_id = ANY(_media_ids));

    DELETE FROM media.media_group mg
    WHERE mg.media_id = ANY(_restricted)
        AND NOT EXISTS
        (
            SELECT 1
            FROM media.category_group cg
            WHERE cg.category_id = _to_category_id
                AND cg.group_id = mg.group_id
        );

    INSERT INTO media.media_group (media_id, group_id, created, created_by)
    SELECT m.id, cg.group_id, NOW(), _user_id
    FROM media.media m
    INNER JOIN media.category c
        ON c.id = _to_category_id
    INNER JOIN media.category_group cg
        ON cg.category_id = c.id
    INNER JOIN media.group g
        ON g.id = cg.group_id
    WHERE m.id = ANY(_restricted)
        AND
        (
            (g.kind = 'personal' AND g.owner_id IN (m.owner_id, c.owner_id))
            -- without any it would be for everybody
            OR
            (
                g.id = media.get_admin_group_id()
                AND
                (
                    NOT _is_admin
                    OR NOT EXISTS (SELECT 1 FROM media.media_group mg WHERE mg.media_id = m.id)
                )
            )
        )
    ON CONFLICT (media_id, group_id) DO NOTHING;

    IF EXISTS
    (
        SELECT 1
        FROM UNNEST(_restricted) AS r(id)
        WHERE NOT EXISTS (SELECT 1 FROM media.media_group mg WHERE mg.media_id = r.id)
    )
    THEN
        RAISE EXCEPTION 'a restricted photo would be for everybody in category %', _to_category_id;
    END IF;

    DELETE FROM media.category_media cm
    WHERE cm.category_id = _category_id
        AND cm.media_id = ANY(_media_ids);

    IF media.publish_media(_user_id, _to_category_id, _media_ids) <> 0 THEN
        RAISE EXCEPTION 'category % did not take the photos', _to_category_id;
    END IF;

    PERFORM media.ensure_category_teaser(_user_id, _category_id);
    PERFORM media.ensure_category_teaser(_user_id, _to_category_id);

    UPDATE media.category c
    SET modified = NOW(),
        modified_by = _user_id
    WHERE c.id = _category_id;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES
    (
        _user_id,
        'category.move_media',
        'category',
        _category_id,
        JSONB_BUILD_OBJECT
        (
            'to', (SELECT JSONB_BUILD_OBJECT('categoryId', c.id, 'name', c.name) FROM media.category c WHERE c.id = _to_category_id),
            'media', _media_ids
        )
    );

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.move_category_media
    TO maw_media;
