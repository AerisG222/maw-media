-- adds photos to a category, all of them or none.  what then happens to them is
-- media.get_add_media_mode.  whoever may publish them can have them wait instead, with _wait, to
-- sort through first.
--
--   0  done
--   1  the caller may not add to this category
--   2  no such category, or one of the photos is not the caller's
--  10  one is the cover of a place, which this category would hide the location of
--  20  one was declined before.  whoever runs the category can still approve it
--  21  the caller would have more than 500 waiting
--  24  one is in another category, or waiting for one
--  26  this category has a copy of one already
--
-- only photos that are the caller's own: adding one shows it to people whoever it belongs to did
-- not choose, so being able to see it, or even to edit it, is not enough.  the library's take an
-- admin (section 4.1).
--
-- one that is there already, or waiting, is left as it is, so a call can be repeated.
--
-- the numbers are among those in media.can_manage_user.
CREATE OR REPLACE FUNCTION media.add_category_media
(
    _user_id UUID,
    _category_id UUID,
    _media_ids UUID[],
    _wait BOOLEAN = FALSE
)
RETURNS INTEGER
AS $$
DECLARE
    _mode TEXT;
    _is_admin BOOLEAN;
    _is_free BOOLEAN;
    _publish BOOLEAN;
    _new UUID[];
    _status INTEGER;
BEGIN
    _is_free := media.reserve_uploads(_category_id, _media_ids);

    -- so that the same photo added twice at once, or while it is decided, is handled in turn
    PERFORM 1 FROM media.category c WHERE c.id = _category_id FOR NO KEY UPDATE;

    _mode := media.get_add_media_mode(_user_id, _category_id);

    IF _mode IS NULL THEN
        RAISE NOTICE 'user % may not add to category %', _user_id, _category_id;

        RETURN CASE
            WHEN EXISTS (SELECT 1 FROM media.user_category uc WHERE uc.category_id = _category_id AND uc.user_id = _user_id) THEN 1
            ELSE 2
        END;
    END IF;

    _is_admin := media.get_is_admin(_user_id);

    IF EXISTS
    (
        SELECT 1
        FROM UNNEST(_media_ids) AS r(id)
        LEFT OUTER JOIN media.media m
            ON m.id = r.id
            AND (_is_admin OR m.owner_id = _user_id)
        WHERE m.id IS NULL
    )
    THEN
        RAISE NOTICE 'not all of these photos are for user % to add', _user_id;
        RETURN 2;
    END IF;

    IF NOT media.reserve_media(_category_id, _media_ids) THEN
        RAISE NOTICE 'a photo for category % is in another, or waiting for it', _category_id;
        RETURN 24;
    END IF;

    IF NOT _is_free THEN
        RAISE NOTICE 'category % has a copy of one of these', _category_id;
        RETURN 26;
    END IF;

    _publish := _mode = 'publish' AND NOT COALESCE(_wait, FALSE);

    IF _mode = 'submit' AND EXISTS
    (
        SELECT 1
        FROM media.category_submission s
        WHERE s.category_id = _category_id
            AND s.media_id = ANY(_media_ids)
            AND s.declined_at IS NOT NULL
    )
    THEN
        RAISE NOTICE 'a photo was declined for category % before', _category_id;
        RETURN 20;
    END IF;

    _new := ARRAY
    (
        SELECT DISTINCT r.id
        FROM UNNEST(_media_ids) AS r(id)
        WHERE NOT EXISTS
            (
                SELECT 1
                FROM media.category_media cm
                WHERE cm.category_id = _category_id
                    AND cm.media_id = r.id
            )
            AND
            (
                _publish
                OR NOT EXISTS
                (
                    SELECT 1
                    FROM media.category_submission s
                    WHERE s.category_id = _category_id
                        AND s.media_id = r.id
                )
            )
    );

    IF CARDINALITY(_new) = 0 THEN
        RETURN 0;
    END IF;

    IF _publish THEN
        _status := media.publish_media(_user_id, _category_id, _new);

        IF _status <> 0 THEN
            RETURN _status;
        END IF;

        PERFORM media.ensure_category_teaser(_user_id, _category_id);
    ELSE
        IF _mode = 'submit' THEN
            -- so that two calls at once, for two categories, are both counted
            PERFORM 1 FROM media.user u WHERE u.id = _user_id FOR NO KEY UPDATE;

            IF CARDINALITY(_new) +
            (
                SELECT COUNT(1)
                FROM media.category_submission s
                WHERE s.submitted_by = _user_id
                    AND s.declined_at IS NULL
            ) > 500
            THEN
                RAISE NOTICE 'user % has too many photos waiting', _user_id;
                RETURN 21;
            END IF;
        END IF;

        INSERT INTO media.category_submission (category_id, media_id, submitted_by, created)
        SELECT _category_id, n.id, _user_id, NOW()
        FROM UNNEST(_new) AS n(id);

        -- as media.publish_media does
        UPDATE media.upload up
        SET category_id = _category_id,
            modified = NOW()
        WHERE up.media_id = ANY(_new)
            AND up.category_id <> _category_id;
    END IF;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES
    (
        _user_id,
        CASE WHEN _publish THEN 'category.add_media' ELSE 'category.submit_media' END,
        'category',
        _category_id,
        JSONB_BUILD_OBJECT('media', _new)
    );

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.add_category_media
    TO maw_media;
